import Testing
import Foundation
import AppKit
import Combine
#if SWIFT_PACKAGE
import NativeBridgeKit
@testable import JavMetaLiteMac
import WorkerKit
#else
@testable import JavMetaLiteMac
#endif

@Suite(.serialized) @MainActor struct WorkspaceInteractionTests {
    private let preferences = TestPreferenceDomain()
    @Test func receiptKeepsTheReviewedMovieWhenTheEditorChanges() throws {
        let store = WorkspaceStore(defaults: preferences.defaults)
        store.update(.object(["jobId": .string("a"), "metadata": .object([
            "id": .string("TIDE-001"), "title": .string("TIDE-001 · North of the Tide")
        ])]))
        let job = try #require(store.jobWithID("a"))
        let heading = MovieHeading(id: "TIDE-001", title: "North of the Tide")
        store.edit("title", value: "Unsent edit", job: job)
        #expect(store.displayTitle(for: job) == "Unsent edit")
        #expect(store.reviewedHeading("a") == heading)
        let receipt = JSONValue.object(["jobResults": .array([.object([
            "jobId": .string("a"), "status": .string("Completed")
        ])])])
        store.applySaveOutcome(receipt)
        store.edit("title", value: "Another edit", job: job)
        store.update(.object(["jobId": .string("a"), "metadata": .object([
            "id": .string("TIDE-002"), "title": .string("Another movie")
        ])]))
        #expect(store.resultHeadings["a"] == heading)
        store.applySaveOutcome(receipt)
        #expect(store.resultHeadings["a"] == MovieHeading(id: "TIDE-002", title: "Another movie"))
        store.applySaveOutcome(.object([:]))
        #expect(store.resultHeadings.isEmpty)
    }

    @Test func movieResultsKeepFinderPathsAndGroupOnlyConsecutiveFilesInTheSameFolder() {
        let folder = "/tmp/合成 e\u{301} 100%/TIDE-001/"
        let stills = folder + "extrafanart/"
        let paths = [folder + "TIDE-001.mp4", folder + "TIDE-001.nfo", stills + "fanart1.jpg",
                     stills + "fanart2.jpg", folder + "poster.jpg", folder.precomposedStringWithCanonicalMapping + "cover.jpg"]
        let result = MovieResult(.object(["jobId": .string("a"), "status": .string("Completed"),
                                          "outputs": .array(paths.map(JSONValue.string))]))
        #expect(result.jobID == "a" && result.status == "completed" && result.hasDetails)
        #expect(result.outputs.count == paths.count)
        for (index, path) in paths.enumerated() {
            let file = result.file(at: index)
            #expect(file.path.utf8.elementsEqual(path.utf8))
            #expect(file.name == URL(fileURLWithPath: path, isDirectory: false).lastPathComponent)
            #expect((file.folder == nil) == [1, 3].contains(index))
        }
    }

    @Test func movieResultsDistinguishPartialQueriesErrorsAndRowsWithoutDetails() {
        let attempt = JSONValue.object(["displayName": .string("Example"), "success": .bool(true)])
        let query = MovieResult(.object(["status": .string("Completed"), "attempts": .array([attempt])]))
        #expect(query.hasDetails && query.outputs.isEmpty && query.attempts == [attempt])
        let partial = MovieResult(.object(["status": .string("Completed"), "outcome": .string("partialFailure"),
                                           "warnings": .array([.string("Unavailable")])]))
        #expect(partial.hasDetails && partial.status == "partial" && partial.warnings == ["Unavailable"])
        let error = MovieResult(.object(["status": .string("Failed"), "error": .object(["message": .string("Changed")])]))
        #expect(error.hasDetails && error.status == "failed" && error.error == "Changed")
        for status in ["NotStarted", "Canceled", "Completed"] {
            #expect(!MovieResult(.object(["status": .string(status), "outputs": .array([])])).hasDetails)
        }
    }

    @Test(.enabled(if: ProcessInfo.processInfo.environment["JAVMETALITE_SEARCH_TEST_HOST"] != nil))
    func importsStayLocalUntilExplicitQueryUsesChosenSource() async throws {
        _ = NSApplication.shared
        let executable = try #require(ProcessInfo.processInfo.environment["JAVMETALITE_SEARCH_TEST_HOST"])
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let config = root.appendingPathComponent("responses.json")
        let libreURL = "https://www.libredmm.com/api/v1/movies/IPX-081"
        let r18URL = "https://r18.dev/videos/vod/movies/detail/-/combined=ipx00081/json"
        let fixture = """
        {"routes":[
          {"url":"\(libreURL)","responses":[{"status":200,"json":{"movie":{"code":"IPX-081","title":"Libre title","products":[{"content_id":"ipx00081","preferred":true}]}}}]},
          {"url":"\(r18URL)","responses":[{"status":200,"json":{"dvd_id":"IPX-081","content_id":"ipx00081","title":"R18 title"}}]}
        ]}
        """
        try Data(fixture.utf8).write(to: config)
        let store = WorkspaceStore(engineExecutable: { URL(fileURLWithPath: executable) },
            engineArguments: ["--data-root", root.appendingPathComponent("state").path, "--fixture-config", config.path],
            defaults: preferences.defaults)
        await store.start()
        func requestURLs() async throws -> [String] {
            let recorded = try await store.worker.request("fixture.requests")
            return recorded["requests"].arrayValue.filter { $0["kind"].stringValue == "http" }.map { $0["url"].stringValue }
        }
        do {
            let movie = root.appendingPathComponent("IPX-081.mp4")
            try Data("synthetic video".utf8).write(to: movie)
            await store.importPaths([movie.path])
            let imported = try #require(store.selectedJob)
            #expect(imported.metadata["id"].stringValue == "IPX-081" && imported.searchAttempts.isEmpty)
            #expect(store.discoveryReview == nil && store.preview == nil)
            store.sourceMode = "r18dev"
            #expect(try await requestURLs() == [])
            store.searchActionTargets(); try await idle(store)
            #expect(try await requestURLs() == [r18URL])
            #expect(store.selectedJob?.metadata["title"].stringValue == "R18 title")
            store.sourceMode = "libredmm"
            #expect(try await requestURLs() == [r18URL])
            #expect(store.selectedJob?.metadata["title"].stringValue == "R18 title")
            store.searchActionTargets(); try await idle(store)
            #expect(try await requestURLs() == [r18URL, libreURL])
            #expect(store.selectedJob?.metadata["title"].stringValue == "Libre title")
            store.selectReviewSource("r18dev", jobID: imported.jobID, metadataOnly: true); try await idle(store)
            let cached = try #require(store.selectedJob)
            #expect(cached.metadata["title"].stringValue == "R18 title" && store.reviewSource(cached) == "r18dev")
            #expect(store.sourceMode == "libredmm")
            #expect(!FileManager.default.fileExists(atPath: movie.deletingPathExtension().appendingPathExtension("nfo").path))

            let folder = root.appendingPathComponent("Local")
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            let local = folder.appendingPathComponent("DEMO-002.mp4")
            try Data("local video".utf8).write(to: local)
            try Data("<movie><id>DEMO-002</id><title>DEMO-002 · Local review</title></movie>".utf8)
                .write(to: local.deletingPathExtension().appendingPathExtension("nfo"))
            await store.importPaths([folder.path])
            let confirmation = try #require(store.confirmDiscovery())
            await confirmation.value
            let review = try #require(store.jobs.first { $0.metadata["id"].stringValue == "DEMO-002" })
            #expect(review.metadata["title"].stringValue == "DEMO-002 · Local review")
            #expect(store.displayTitle(for: review) == "Local review")
            #expect(review.searchAttempts.isEmpty)
            #expect(try await requestURLs() == [r18URL, libreURL])
        } catch { await store.worker.shutdown(); throw error }
        await store.worker.shutdown()
    }

    @Test func workspaceSettingsRestoreWithoutRestoringQueueDraftsOrPlans() {
        let store = WorkspaceStore(defaults: preferences.defaults)
        store.writeNfo = false; store.writePoster = true; store.writeFanart = true; store.writeSamples = true
        store.replaceLocalSamples = true; store.renameVideo = true; store.includeIDInTitle = true
        store.skipSavePreview = true; store.targetMode = "CustomRootNumberFolder"; store.customRootDirectory = "/tmp/合成 root"
        store.sourceMode = "custom"; store.queueVisible = false; store.inspectorVisible = false
        store.moreOptionsExpanded = true; store.importRecursively = false
        store.sourceProfile["titleSource"] = "r18dev"
        store.drafts["not-persistent"] = ["title": "Do not restore unsaved work as preferences"]
        store.checkedJobIDs = ["not-persistent"]
        let restored = WorkspaceStore(defaults: preferences.defaults)
        #expect(!restored.writeNfo && restored.writePoster && restored.writeFanart && restored.writeSamples)
        #expect(restored.replaceLocalSamples && restored.renameVideo && restored.includeIDInTitle && restored.skipSavePreview)
        #expect(restored.targetMode == "CustomRootNumberFolder" && restored.customRootDirectory == "/tmp/合成 root")
        #expect(restored.sourceMode == "custom" && restored.sourceProfile["titleSource"] == "r18dev")
        #expect(!restored.queueVisible && !restored.inspectorVisible && restored.moreOptionsExpanded && !restored.importRecursively)
        #expect(restored.jobs.isEmpty && restored.drafts.isEmpty && restored.checkedJobIDs.isEmpty && restored.preview == nil)
        #expect(!restored.previewStale && restored.saveOptionsPayload["overwriteExisting"].boolValue)
        restored.writeSamples = false
        #expect(!restored.replaceLocalSamples)
        restored.writeSamples = true
        #expect(!restored.saveOptionsPayload["replaceLocalExtrafanart"].boolValue)
        #expect(!WorkspaceStore(defaults: preferences.defaults).replaceLocalSamples)
        restored.targetMode = "SourceNumberFolder"
        #expect(WorkspaceStore(defaults: preferences.defaults).targetMode == "SourceNumberFolder")
    }
    @Test func preferenceMigrationAndInvalidValuesKeepSafeDefaults() {
        preferences.defaults.set(true, forKey: "skipSavePreview")
        let legacy = WorkspaceStore(defaults: preferences.defaults)
        #expect(legacy.skipSavePreview && legacy.writeNfo && !legacy.inspectorVisible && legacy.queueVisible)
        #expect(legacy.writePoster && !legacy.renameVideo)
        #expect(!legacy.writeSamples && !legacy.replaceLocalSamples)
        preferences.defaults.set(["targetMode": "unrecognized", "sourceMode": "combined-removed", "customRootDirectory": "relative/path", "writeNfo": "bad", "writeSamples": false, "replaceLocalSamples": true], forKey: WorkspaceStore.workspacePreferencesKey)
        let invalid = WorkspaceStore(defaults: preferences.defaults)
        #expect(invalid.targetMode == "VideoDirectory" && invalid.sourceMode == "libredmm" && invalid.customRootDirectory.isEmpty && invalid.writeNfo)
        #expect(!invalid.writeSamples && !invalid.replaceLocalSamples)
        invalid.writeSamples = true
        #expect(!invalid.replaceLocalSamples)
    }
    @Test(.enabled(if: ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"] != nil))
    func engineStartupDoesNotResetRestoredSaveControls() async throws {
        _ = NSApplication.shared
        let path = try #require(ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"])
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("JML-prefs-\(UUID())")
        defer { try? FileManager.default.removeItem(at: directory) }
        let first = WorkspaceStore(defaults: preferences.defaults)
        first.writePoster = true; first.writeFanart = true; first.writeSamples = true; first.includeIDInTitle = false
        first.targetMode = "CustomRootNumberFolder"; first.customRootDirectory = directory.path; first.renameVideo = true
        let store = WorkspaceStore(engineExecutable: { URL(fileURLWithPath: path) }, engineArguments: ["--data-root", directory.appendingPathComponent("state").path], defaults: preferences.defaults)
        await store.start()
        #expect(store.ready && store.writePoster && store.writeFanart && store.writeSamples && !store.includeIDInTitle)
        #expect(store.targetMode == "CustomRootNumberFolder" && store.customRootDirectory == directory.path && store.renameVideo)
        await store.worker.shutdown()
    }
    @Test func removedJobsReleaseReviewStateWhileRemainingDraftAndUndoSurvive() async throws {
        _ = NSApplication.shared
        let f = try QueueInteractionFixture(); defer { f.remove() }; let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            _ = try await store.worker.start(executable: URL(fileURLWithPath: "/usr/bin/python3"), arguments: [f.script.path, f.jobs.path, f.cache.path])
            store.ready = true; try await store.refresh()
            let removed = try #require(store.jobs.first { $0.jobID == "b" })
            store.artworkSourceByJob["b"] = "local"
            weak var discarded = store.editorSession(field: "title", jobID: "b")
            let kept = store.editorSession(field: "title", jobID: "c")
            kept.configure(value: "Keep this draft", label: "Title", editable: true, multiline: false)
            kept.textView.undoManager?.beginUndoGrouping()
            kept.textView.insertText("!", replacementRange: NSRange(location: 15, length: 0))
            kept.textView.undoManager?.endUndoGrouping()
            store.drafts["c"] = ["title": "Keep this draft!"]
            store.remove(removed); try await idle(store)
            #expect(!store.jobs.contains { $0.jobID == "b" })
            #expect(store.jobLabel("b") == tr("unknownID") && store.artworkSourceByJob["b"] == nil)
            #expect(discarded == nil)
            #expect(store.drafts["c"]?["title"] == "Keep this draft!" && kept.textView.undoManager?.canUndo == true)
            kept.textView.undoManager?.undo()
            #expect(kept.textView.string == "Keep this draft")
            // Snapshot removal also occurs after confirmed-part saves; it must
            // retire the old editor rather than retain an invisible job forever.
            weak var retired = store.editorSession(field: "plot", jobID: "unknown")
            store.drafts["unknown"] = ["plot": "Retired synthetic draft"]
            store.artworkSourceByJob["unknown"] = "local"
            _ = try await store.worker.request("jobs.remove", params: .object(["jobIds": .array([.string("unknown")])]))
            try await store.refresh()
            #expect(retired == nil && store.drafts["unknown"] == nil && store.artworkSourceByJob["unknown"] == nil)
            #expect(store.jobLabel("unknown") == tr("unknownID"))
            #expect(store.drafts["c"]?["title"] == "Keep this draft!")
            #expect(try f.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func snapshotReconciliationPublishesOneCompleteListAndSkipsIdenticalJobs() async throws {
        _ = NSApplication.shared
        let fixture = try QueueInteractionFixture(); defer { fixture.remove() }
        let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            _ = try await store.worker.start(executable: URL(fileURLWithPath: "/usr/bin/python3"), arguments: [fixture.script.path, fixture.jobs.path, fixture.cache.path])
            var rows: [JSONValue] = (0..<1000).map { number in .object([
                "jobId": .string("bulk-\(number)"), "reviewRevision": .number(1),
                "metadata": .object(["id": .string("DEMO-\(10000 + number)"), "title": .string("合成标题 \(number)")]),
                "videoPaths": .array([.string(fixture.video.path)]), "artwork": .array([])
            ]) }
            _ = try await store.worker.request("fixture.installJobs", params: .object(["jobs": .array(rows)]))
            var publishedCounts: [Int] = []
            let updates = store.$jobs.dropFirst().sink { publishedCounts.append($0.count) }; defer { updates.cancel() }
            try await store.refresh()
            #expect(publishedCounts == [1000], "Subscribers must not receive a succession of partial queues.")
            publishedCounts = []
            try await store.refresh()
            #expect(publishedCounts.isEmpty)

            // Native orphan state still needs retirement even when the job array is identical.
            weak var orphan = store.editorSession(field: "plot", jobID: "local-orphan")
            store.drafts["local-orphan"] = ["plot": "Retire only this local draft"]
            store.artworkSourceByJob["local-orphan"] = "local"
            try await store.refresh()
            #expect(publishedCounts.isEmpty && orphan == nil)
            #expect(store.drafts["local-orphan"] == nil && store.artworkSourceByJob["local-orphan"] == nil)

            var changed = rows[500].objectValue
            changed["reviewRevision"] = .number(2)
            changed["metadata"] = .object(["id": .string("DEMO-10500"), "title": .string("Only this authoritative title changed")])
            rows[500] = .object(changed)
            _ = try await store.worker.request("fixture.installJobs", params: .object(["jobs": .array(rows)]))
            try await store.refresh()
            #expect(publishedCounts == [1000])
            #expect(store.jobs[500].metadata["title"].stringValue == "Only this authoritative title changed")
            #expect(store.jobs[500].reviewRevision == 2)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func snapshotReorderAndRetirementKeepRemainingDraftUndoAndSelection() async throws {
        _ = NSApplication.shared
        let fixture = try QueueInteractionFixture(); defer { fixture.remove() }
        let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            _ = try await store.worker.start(executable: URL(fileURLWithPath: "/usr/bin/python3"), arguments: [fixture.script.path, fixture.jobs.path, fixture.cache.path])
            var rows = try JSONDecoder().decode([JSONValue].self, from: Data(contentsOf: fixture.jobs))
            var c = rows[2].objectValue
            c["artwork"] = .array([.object(["artworkId": .string("c-cover"), "source": .string("local"), "contentKey": .string("stable-content")])])
            rows[2] = .object(c)
            _ = try await store.worker.request("fixture.installJobs", params: .object(["jobs": .array(rows)]))
            store.ready = true; try await store.refresh(); store.selectNavigation(["c"])
            store.checkedJobIDs = ["b", "c"]
            store.artworkSourceByJob["c"] = "local"
            weak var retired = store.editorSession(field: "plot", jobID: "b")
            store.drafts["b"] = ["plot": "Authoritatively retired later"]
            let retained = store.editorSession(field: "title", jobID: "c")
            retained.configure(value: "Keep this draft", label: "Title", editable: true, multiline: false)
            retained.textView.undoManager?.beginUndoGrouping()
            retained.textView.insertText("!", replacementRange: NSRange(location: 15, length: 0))
            retained.textView.undoManager?.endUndoGrouping()
            store.drafts["c"] = ["title": "Keep this draft!"]
            var publications = 0
            let updates = store.$jobs.dropFirst().sink { _ in publications += 1 }; defer { updates.cancel() }

            let reordered = [rows[2], rows[0], rows[1], rows[3]]
            _ = try await store.worker.request("fixture.installJobs", params: .object(["jobs": .array(reordered)]))
            try await store.refresh()
            #expect(publications == 1 && store.jobs.map(\.jobID) == ["c", "a", "b", "unknown"])
            #expect(store.selectedID == "c" && store.navigationSelection == ["c"] && store.checkedJobIDs == ["b", "c"])
            #expect(store.editorSession(field: "title", jobID: "c") === retained && retained.textView.undoManager?.canUndo == true)
            #expect(store.drafts["c"]?["title"] == "Keep this draft!" && store.artworkSourceByJob["c"] == "local")
            #expect(store.jobLabel("c") == "DEMO-103 · Synthetic c")

            _ = try await store.worker.request("fixture.installJobs", params: .object(["jobs": .array([rows[2], rows[0]])]))
            try await store.refresh()
            #expect(publications == 2 && retired == nil && store.drafts["b"] == nil)
            #expect(store.selectedID == "c" && store.checkedJobIDs == ["c"])
            #expect(store.jobLabel("b") == tr("unknownID") && store.artworkSourceByJob["c"] == "local")
            #expect(store.drafts["c"]?["title"] == "Keep this draft!")
            retained.textView.undoManager?.undo()
            #expect(retained.textView.string == "Keep this draft")
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func equalSingleJobUpdatesAreSkippedButAdvisoryChangesStillPublish() async throws {
        _ = NSApplication.shared
        let fixture = try QueueInteractionFixture(); defer { fixture.remove() }
        let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            _ = try await store.worker.start(executable: URL(fileURLWithPath: "/usr/bin/python3"), arguments: [fixture.script.path, fixture.jobs.path, fixture.cache.path])
            try await store.refresh()
            let raw = try JSONDecoder().decode([JSONValue].self, from: Data(contentsOf: fixture.jobs))[0]
            var publications = 0
            let updates = store.$jobs.dropFirst().sink { _ in publications += 1 }; defer { updates.cancel() }
            store.update(raw)
            #expect(publications == 0)
            var changed = raw.objectValue
            changed["coverQuality"] = .object(["state": .string("lowResolution"), "width": .number(100), "height": .number(50)])
            changed["warnings"] = .array([.string("Synthetic advisory")])
            changed["hasFailedSources"] = .bool(true)
            changed["searchAttempts"] = .array([.object(["source": .string("libredmm"), "success": .bool(false)])])
            store.update(.object(changed))
            let job = try #require(store.jobs.first { $0.jobID == "a" })
            #expect(publications == 1 && job.reviewRevision == raw["reviewRevision"].intValue)
            #expect(store.hasLowResolutionCover(job) && job.warnings == ["Synthetic advisory"] && job.hasFailedSources)
            #expect(job.searchAttempts.count == 1)
            store.update(.object(changed))
            #expect(publications == 1)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func menuRetryUsesRecordedFailedSourcesAfterChangingQueryMode() async throws {
        _ = NSApplication.shared
        let f = try QueueInteractionFixture(); defer { f.remove() }; let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            _ = try await store.worker.start(executable: URL(fileURLWithPath: "/usr/bin/python3"), arguments: [f.script.path, f.jobs.path, f.cache.path])
            store.ready = true; try await store.refresh(); store.selectNavigation(["b"]); store.checkedJobIDs = ["b"]
            store.sourceMode = "r18dev"
            #expect(store.canRetrySources)
            store.search(retry: true); try await idle(store)
            let state = try await store.worker.request("fixture.state")
            #expect(state["searches"].arrayValue.last?["sourceMode"].stringValue == "libredmm", "Retry the recorded failed source even when the new-query menu has changed.")
            #expect(state["searches"].arrayValue.last?["jobIds"].arrayValue == [.string("b")])
            #expect(store.sourceMode == "r18dev" && store.checkedJobIDs == ["b"])
            #expect(try f.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func queueFiltersTrackRevisionsDraftsAndHiddenChecksIndependently() {
        _ = NSApplication.shared
        let store = WorkspaceStore(defaults: preferences.defaults)
        func movie(_ id: String, _ title: String, busy: Bool = false, lookup: Bool = false) -> MovieJobSnapshot {
            MovieJobSnapshot(.object([
                "jobId": .string(id), "metadata": .object(["id": .string(id), "title": .string(title)]),
                "videoPaths": .array([.string("/tmp/invisible-folder/Archive-\(id).mkv")]),
                "busy": .bool(busy), "lookupOnly": .bool(lookup), "saveState": .string("Completed"),
                "artwork": .array([.object(["artworkId": .string("landscape"), "source": .string("local"),
                                            "selected": .bool(true), "kind": .string("fanart")])])
            ]))
        }
        let first = movie("A", "潮汐"), second = movie("B", "北岸"), third = movie("C", "夜行")
        store.ready = true
        store.capabilities = .object(["batchSave": .bool(true)])
        store.jobs = [first, second, third]
        store.selectNavigation(["B"])
        store.setAllChecks(true)
        store.searchText = " 潮汐 "
        #expect(store.visibleJobs == [first] && store.hiddenCheckedCount == 2)
        store.checkVisibleOnly() // Outside batch mode the menu is unavailable.
        #expect(store.checkedJobIDs == ["A", "B", "C"])
        store.showBatchOverview()
        #expect(store.canPreviewActionTargets && store.canSearchActionTargets)
        store.checkVisibleOnly()
        #expect(store.checkedJobs == [first] && store.hiddenCheckedCount == 0 && store.selectedID == "B")
        store.searchText = "invisible-folder"
        #expect(store.visibleJobs.isEmpty && store.hiddenCheckedCount == 1)
        store.searchText = "archive-b"
        #expect(store.visibleJobs == [second] && store.hiddenCheckedCount == 1)
        store.setAllChecks(true)
        store.searchText = "潮汐"
        #expect(store.unsavedCount == 0 && store.categoryJobs(.pending).isEmpty)
        store.edit("title", value: "潮汐の記憶", job: second)
        #expect(store.visibleJobs == [first, second] && store.categoryJobs(.pending) == [second])
        #expect(store.unsavedCount == 1 && store.hiddenCheckedCount == 1)
        store.edit("title", value: "北岸", job: second)
        #expect(store.unsavedCount == 0 && store.visibleJobs == [first] && store.categoryJobs(.pending).isEmpty)
        store.edit("id", value: "  ", job: first)
        #expect(!store.canSearchActionTargets)
        store.edit("id", value: "NEW-999", job: first)
        store.searchText = "new-999"
        #expect(store.visibleJobs == [first] && store.canSearchActionTargets)
        store.searchText = ""
        store.queueCategory = .issues
        #expect(store.visibleJobs.isEmpty)
        store.artworkLowResolution.insert("B/landscape")
        #expect(store.visibleJobs == [second] && store.hiddenCheckedCount == 2)
        store.artworkLowResolution.removeAll()
        #expect(store.visibleJobs.isEmpty && store.hiddenCheckedCount == 3)
        store.queueCategory = .all
        store.jobs = [third, movie("B", "New title", busy: true), first]
        #expect(store.selectedJob?.metadata["title"].stringValue == "New title")
        #expect(!store.canSearchActionTargets && !store.canPreviewActionTargets)
        store.jobs[1] = movie("B", "New title", lookup: true)
        #expect(store.canSearchActionTargets && !store.canPreviewActionTargets)
        store.jobs = [third, first]
        #expect(store.checkedJobs == [third, first] && store.selectedJob == nil && store.canPreviewActionTargets)
        store.setAllChecks(false)
        #expect(!store.canSearchActionTargets && !store.canPreviewActionTargets)
    }

    @Test func arrowNavigationFollowsVisibleRowsAndZeroOutputsBlockPreviews() {
        _ = NSApplication.shared
        let store = WorkspaceStore(defaults: preferences.defaults)
        store.jobs = ["A", "B", "C", "D"].map { id in
            MovieJobSnapshot(.object(["jobId": .string(id), "metadata": .object([
                "id": .string(id), "title": .string(id == "B" ? "Hidden" : "Visible")
            ])]))
        }
        store.ready = true
        store.capabilities = .object(["batchSave": .bool(true), "confirmParts": .bool(true)])
        store.checkedJobIDs = ["A", "B"]
        store.selectNavigation(["B"])
        store.searchText = "Visible"
        store.moveQueueSelection(by: 1)
        store.moveQueueSelection(by: 1)
        #expect(store.queueNavigationSelection == ["C"])
        #expect(store.flushPendingQueueUpdates(commit: { true }) && store.selectedID == "C")
        store.moveQueueSelection(by: -1)
        store.moveQueueSelection(by: -1)
        #expect(store.flushPendingQueueUpdates(commit: { true }) && store.selectedID == "A")
        store.searchText = "No matches"
        store.moveQueueSelection(by: 1)
        #expect(store.selectedID == "A" && store.checkedJobIDs == ["A", "B"])
        store.searchText = ""
        store.writeNfo = false
        store.writePoster = false
        store.writeFanart = false
        #expect(store.selectedOutputCount == 0 && !store.canPreviewActionTargets && store.canSearchActionTargets)
        store.showBatchOverview()
        #expect(!store.canPreviewActionTargets && !store.canReviewParts && store.canSearchActionTargets)
        store.moveQueueSelection(by: 1)
        #expect(store.queueNavigationSelection == ["A"] && store.checkedJobIDs == ["A", "B"])
        store.writeSamples = true
        #expect(store.selectedOutputCount == 1 && store.canPreviewActionTargets && store.canReviewParts)
    }

    @Test func finishDuringStatusReadWakesExactlyOnePollAndCancellationStillPropagates() async throws {
        let delay = OperationPollDelay()
        // Two notifications before the first pause coalesce. The next read
        // still needs a fresh notification or the fallback timer.
        delay.wake()
        delay.wake()
        var polls = 0
        let task = Task { @MainActor in
            for _ in 0..<3 {
                try await delay.pause(for: .seconds(30))
                polls += 1
            }
        }
        defer { task.cancel() }
        for _ in 0..<200 where !delay.isWaiting { try await Task.sleep(for: .milliseconds(5)) }
        try #require(polls == 1 && delay.isWaiting)
        delay.wake()
        for _ in 0..<200 where polls < 2 { try await Task.sleep(for: .milliseconds(5)) }
        try #require(polls == 2 && delay.isWaiting)
        task.cancel()
        await #expect(throws: CancellationError.self) { try await task.value }
        #expect(!delay.isWaiting && polls == 2)
        try await delay.pause(for: .zero)
    }

    @Test func transferProgressUsesOnlyTheActivePhaseAndDoesNotRefreshTheWholeWindow() {
        let store = WorkspaceStore(defaults: preferences.defaults)
        func progress(_ id: String, _ sequence: Int, _ phase: String, _ done: Double, _ total: Double) {
            store.receive(.object(["method": .string("operation.progress"), "params": .object([
                "operationId": .string(id), "sequence": .number(Double(sequence)), "phase": .string(phase),
                "details": .object(["completedBytes": .number(done), "totalBytes": .number(total),
                                     "currentIndex": .number(2), "totalJobs": .number(3)])
            ])]))
        }
        store.operationID = "save"
        progress("save", 2, "CopyingMovie", 4_000_000_000, 8_000_000_000)
        #expect(store.transferMeter.reading?.fraction == 0.5)
        var changes = 0
        let updates = store.objectWillChange.sink { changes += 1 }
        defer { updates.cancel() }
        progress("other", 1, "CopyingMovie", 3, 4)
        progress("save", 1, "CopyingMovie", 1, 2)
        progress("save", 3, "CopyingMovie", 6_000_000_000, 8_000_000_000)
        #expect(changes == 0 && store.transferMeter.reading?.fraction == 0.75)
        progress("save", 4, "VerifyingMovie", 0, 800)
        #expect(store.phase == "verifyingmovie" && store.transferMeter.reading?.fraction == 0)
        progress("save", 5, "VerifyingSource", 2, 0)
        #expect(store.transferMeter.reading == nil)
        progress("save", 6, "VerifyingSource", 400, 800)
        #expect(store.transferMeter.reading?.fraction == 0.5)
        progress("save", 7, "Committing", 800, 800)
        #expect(store.transferMeter.reading == nil)
        progress("save", 8, "CopyingMovie", 1, 2)
        store.operationID = nil
        #expect(store.transferMeter.reading == nil && store.currentJobIndex == 0 && store.totalOperationJobs == 0)
    }

    @Test func completedNotificationsReleasePayloadsAndProgressIsBounded() {
        let store = WorkspaceStore(defaults: preferences.defaults)
        for i in 0..<200 {
            let payload = String(repeating: "X", count: 262144) + "-\(i)"
            store.receive(.object(["method": .string("operation.finished"), "params": .object([
                "operationId": .string("completed-\(i)"), "sequence": .number(5), "phase": .string("completed"),
                "result": .object(["syntheticPreview": .string(payload)])
            ])]))
        }
        #expect(store.operationProgressRetention.count == 0 && store.operationProgressRetention.bytes == 0)
        for i in 0..<300 {
            store.receive(.object(["method": .string("operation.progress"), "params": .object([
                "operationId": .string("early-\(i)"), "sequence": .number(1), "phase": .string("preparingPreview"),
                "details": .object(["currentIndex": .number(2), "totalJobs": .number(3), "ignoredPayload": .string(String(repeating: "Y", count: 262144))])
            ])]))
        }
        #expect(store.operationProgressRetention.count <= 128 && store.operationProgressRetention.bytes <= 64 * 1024)
        store.operationID = "current"
        store.receive(.object(["method": .string("operation.progress"), "params": .object([
            "operationId": .string("current"), "sequence": .number(4), "phase": .string("copyingmovie"),
            "details": .object(["currentIndex": .number(2), "totalJobs": .number(3)])
        ])]))
        #expect(store.phase == "copyingmovie" && store.currentJobIndex == 2 && store.totalOperationJobs == 3)
        store.receive(.object(["method": .string("worker.unavailable"), "params": .object([:])]))
        #expect(store.operationProgressRetention.count == 0 && store.operationProgressRetention.bytes == 0)
    }
    @Test func artworkPreviewLeaseSurvivesUnchangedRevisionAndReleasesAfterRemoval() async throws {
        _ = NSApplication.shared
        let fixture = try ArtworkLeasePipeFixture(mode: "ordinary"); defer { fixture.remove() }
        let store = fixture.makeStore(defaults: preferences.defaults)
        do {
            await store.start()
            let job = try #require(store.selectedJob), artwork = try #require(job.artwork.first)
            let key = store.artworkKey(artwork, jobID: job.jobID)
            store.loadArtwork(artwork, jobID: job.jobID)
            try await artworkCondition { store.artworkPaths[key] != nil }
            let adoptedURL = try #require(store.artworkPaths[key])
            var state = try await fixture.state(store.worker)
            let lease = try #require(state["previews"].arrayValue.first?["leaseId"].stringValue)
            #expect(UUID(uuidString: lease) != nil && state["activeLeases"].arrayValue == [.string(lease)])
            #expect(state["releases"].arrayValue.isEmpty && adoptedURL == fixture.preview.resolvingSymlinksInPath())
            #expect(FileManager.default.fileExists(atPath: adoptedURL.path))

            _ = try await store.worker.request("fixture.bumpRevision")
            try await store.refresh()
            let refreshed = try #require(store.selectedJob)
            #expect(refreshed.reviewRevision > job.reviewRevision)
            #expect(store.artworkPaths[key] == adoptedURL)
            store.loadArtwork(try #require(refreshed.artwork.first), jobID: refreshed.jobID)
            state = try await fixture.state(store.worker)
            #expect(state["previews"].arrayValue.count == 1 && state["releases"].arrayValue.isEmpty)
            #expect(state["activeLeases"].arrayValue == [.string(lease)], "A review revision change with identical artwork content must not revoke the displayed URL.")

            store.remove(refreshed)
            try await idle(store)
            state = try await fixture.waitForState(store.worker) { $0["releases"].arrayValue.contains(.string(lease)) }
            #expect(store.jobs.map(\.jobID) == ["other"] && store.artworkPaths[key] == nil)
            #expect(state["activeLeases"].arrayValue.isEmpty)
            #expect(state["previews"].arrayValue.count == 1)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func historicalArtworkLRUReleasesOldLeasesAndReopensWithoutChangingDrafts() async throws {
        _ = NSApplication.shared
        let fixture = try ArtworkLeasePipeFixture(mode: "history"); defer { fixture.remove() }
        let store = WorkspaceStore(engineExecutable: { URL(fileURLWithPath: "/usr/bin/python3") },
            engineArguments: [fixture.script.path, fixture.directory.path], defaults: preferences.defaults,
            artworkHistoryMaximumCount: 2)
        do {
            await store.start()
            let jobs = store.jobs, first = try #require(jobs.first)
            store.drafts[first.jobID] = ["title": "Keep this unsent draft"]
            store.checkedJobIDs = [first.jobID]
            for job in jobs {
                store.selectNavigation([job.jobID])
                let artwork = try #require(job.artwork.first), reader = UUID()
                let key = store.artworkKey(artwork, jobID: job.jobID)
                store.beginArtworkRead(artwork, jobID: job.jobID, readerID: reader)
                try await artworkCondition { store.artworkPaths[key] != nil }
                #expect(store.artworkPreviewRetention.historical <= 2)
                store.endArtworkRead(reader)
            }
            var state = try await fixture.waitForState(store.worker) { $0["activeLeases"].arrayValue.count == 2 }
            #expect(store.artworkPreviewRetention.files == 2 && store.artworkPreviewRetention.historical == 2)
            #expect(state["previews"].arrayValue.count == 8 && state["releases"].arrayValue.count == 6)
            let firstArt = try #require(first.artwork.first), key = store.artworkKey(firstArt, jobID: first.jobID)
            #expect(store.artworkPaths[key] == nil)
            #expect(store.artworkDimensions[key] == CGSize(width: 32, height: 24) && store.artworkLowResolution.contains(key), "Eviction must retain reviewed dimensions and quality warnings.")
            let reader = UUID()
            store.beginArtworkRead(firstArt, jobID: first.jobID, readerID: reader)
            try await artworkCondition { store.artworkPaths[key] != nil }
            state = try await fixture.state(store.worker)
            #expect(state["previews"].arrayValue.count == 9)
            #expect(state["previews"].arrayValue.first?["leaseId"] != state["previews"].arrayValue.last?["leaseId"])
            #expect(store.drafts[first.jobID]?["title"] == "Keep this unsent draft" && store.checkedJobIDs == [first.jobID])
            store.endArtworkRead(reader)
            #expect(store.artworkPreviewRetention.historical == 2)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func visibleReadersAndRetiredDecoderKeepExactLeaseAcrossSameURLReadoption() async throws {
        _ = NSApplication.shared
        let fixture = try ArtworkLeasePipeFixture(mode: "history"); defer { fixture.remove() }
        let store = WorkspaceStore(engineExecutable: { URL(fileURLWithPath: "/usr/bin/python3") },
            engineArguments: [fixture.script.path, fixture.directory.path], defaults: preferences.defaults,
            artworkHistoryMaximumCount: 0)
        do {
            await store.start()
            var job = try #require(store.jobs.first), artwork = try #require(job.artwork.first)
            let key = store.artworkKey(artwork, jobID: job.jobID), first = UUID(), second = UUID()
            store.beginArtworkRead(artwork, jobID: job.jobID, readerID: first)
            store.beginArtworkRead(artwork, jobID: job.jobID, readerID: second)
            try await artworkCondition { store.artworkPaths[key] != nil }
            let url = try #require(store.artworkPaths[key]), decoder = try #require(store.beginArtworkURLRead(url))
            let oldLease = try #require((try await fixture.state(store.worker))["activeLeases"].arrayValue.first)
            store.endArtworkRead(first)
            #expect(store.artworkPaths[key] == url && store.artworkPreviewRetention.readers == 1)
            store.endArtworkRead(second)
            #expect(store.artworkPaths[key] == url && store.artworkPreviewRetention.decoders == 1)
            _ = try await store.worker.request("fixture.bumpContent")
            try await store.refresh()
            #expect(store.artworkPaths[key] == nil && store.artworkPreviewRetention.retiredLeases == 1)
            #expect((try await fixture.state(store.worker))["activeLeases"].arrayValue.contains(oldLease))
            job = try #require(store.jobs.first); artwork = try #require(job.artwork.first)
            let replacementReader = UUID()
            store.beginArtworkRead(artwork, jobID: job.jobID, readerID: replacementReader)
            try await artworkCondition { store.artworkPaths[key] != nil }
            #expect(store.artworkPaths[key] == url, "The fake engine intentionally reuses a URL to exercise exact retired lease IDs.")
            let newLease = try #require((try await fixture.state(store.worker))["previews"].arrayValue.last?["leaseId"])
            #expect(newLease != oldLease)
            store.endArtworkURLRead(decoder)
            let state = try await fixture.waitForState(store.worker) { !$0["activeLeases"].arrayValue.contains(oldLease) }
            #expect(state["activeLeases"].arrayValue == [newLease])
            #expect(store.artworkPreviewRetention.retiredLeases == 0 && store.artworkPaths[key] == url)
            store.endArtworkRead(replacementReader)
            _ = try await fixture.waitForState(store.worker) { $0["activeLeases"].arrayValue.isEmpty }
            #expect(store.artworkPaths.isEmpty && store.artworkPreviewRetention.readers == 0 && store.artworkPreviewRetention.decoders == 0)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func closingViewerAndNavigatingDoNotCancelAnotherVisibleReadersSharedRequest() async throws {
        _ = NSApplication.shared
        let fixture = try ArtworkLeasePipeFixture(mode: "hold-result"); defer { fixture.remove() }
        let store = fixture.makeStore(defaults: preferences.defaults)
        do {
            await store.start()
            let job = try #require(store.jobs.first), artwork = try #require(job.artwork.first), queueReader = UUID()
            let key = store.artworkKey(artwork, jobID: job.jobID)
            store.openArtwork(artwork, job: job)
            store.beginArtworkRead(artwork, jobID: job.jobID, readerID: queueReader, scope: "queue")
            _ = try await fixture.waitForState(store.worker) { $0["pendingResult"].boolValue }
            store.closeArtworkViewer(); store.showingImage = false
            store.selectNavigation(["other"])
            var state = try await fixture.state(store.worker)
            #expect(state["cancellations"].arrayValue.isEmpty && state["releases"].arrayValue.isEmpty)
            #expect(state["activeLeases"].arrayValue.count == 1 && store.artworkPreviewRetention.readers == 1)
            _ = try await store.worker.request("fixture.complete")
            try await artworkCondition { store.artworkPaths[key] != nil }
            state = try await fixture.state(store.worker)
            #expect(state["previews"].arrayValue.count == 1 && state["cancellations"].arrayValue.isEmpty)
            store.endArtworkRead(queueReader)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func artworkHistoryByteBudgetEvictsPayloadButKeepsQualityMetadata() async throws {
        _ = NSApplication.shared
        let fixture = try ArtworkLeasePipeFixture(mode: "history"); defer { fixture.remove() }
        let store = WorkspaceStore(engineExecutable: { URL(fileURLWithPath: "/usr/bin/python3") },
            engineArguments: [fixture.script.path, fixture.directory.path], defaults: preferences.defaults,
            artworkHistoryMaximumCount: 100, artworkHistoryMaximumBytes: 1)
        do {
            await store.start()
            let job = try #require(store.jobs.first), artwork = try #require(job.artwork.first), reader = UUID()
            let key = store.artworkKey(artwork, jobID: job.jobID)
            store.beginArtworkRead(artwork, jobID: job.jobID, readerID: reader)
            try await artworkCondition { store.artworkPaths[key] != nil }
            #expect(store.artworkPreviewRetention.historical == 0, "Visible files do not count against history budget.")
            store.endArtworkRead(reader)
            #expect(store.artworkPaths[key] == nil && store.artworkPreviewRetention.historyBytes == 0)
            #expect(store.artworkDimensions[key] == CGSize(width: 32, height: 24) && store.artworkLowResolution.contains(key))
            _ = try await fixture.waitForState(store.worker) { $0["activeLeases"].arrayValue.isEmpty }
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test(.enabled(if: ProcessInfo.processInfo.environment["JAVMETALITE_SEARCH_TEST_HOST"] != nil))
    func historicalPreviewReclamationPrecedesAdmissionWithRealTwoFileCache() async throws {
        _ = NSApplication.shared
        let executable = try #require(ProcessInfo.processInfo.environment["JAVMETALITE_SEARCH_TEST_HOST"])
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("JML bounded history \(UUID())")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let config = directory.appendingPathComponent("config.json")
        try Data(#"{"artworkCacheLimits":{"maximumBytes":1048576,"maximumFiles":2,"maximumLeases":16}}"#.utf8).write(to: config)
        var originals: [URL: Data] = [:], videos: [String] = []
        for index in 0..<8 {
            let movie = directory.appendingPathComponent("DEMO-\(700 + index)")
            try FileManager.default.createDirectory(at: movie, withIntermediateDirectories: true)
            let video = movie.appendingPathComponent("DEMO-\(700 + index).mp4"), image = movie.appendingPathComponent("poster.png")
            let bytes = Data("Synthetic protected source \(index)".utf8)
            let bitmap = try #require(NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 32 + index, pixelsHigh: 24, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: (32 + index) * 4, bitsPerPixel: 32))
            memset(bitmap.bitmapData, Int32(60 + index), bitmap.bytesPerRow * bitmap.pixelsHigh)
            let png = try #require(bitmap.representation(using: .png, properties: [:]))
            try bytes.write(to: video); try png.write(to: image)
            originals[video] = bytes; originals[image] = png; videos.append(video.path)
        }
        let store = WorkspaceStore(engineExecutable: { URL(fileURLWithPath: executable) },
            engineArguments: ["--data-root", directory.appendingPathComponent("state").path, "--fixture-config", config.path],
            defaults: preferences.defaults, artworkHistoryMaximumCount: 1)
        do {
            await store.start()
            let found = try await store.waitOperation(try await store.worker.request("workspace.discoverInputs", params: .object(["paths": .array(videos.map(JSONValue.string)), "recursive": .bool(false)])))
            _ = try await store.waitOperation(try await store.worker.request("workspace.importDiscovery", params: .object(["discoveryId": found["discoveryId"], "selectedItemIds": .array(found["items"].arrayValue.map { $0["itemId"] })])))
            try await store.refresh()
            #expect(store.jobs.count == 8)
            for job in store.jobs {
                let art = try #require(job.artwork.first), reader = UUID(), key = store.artworkKey(art, jobID: job.jobID)
                store.beginArtworkRead(art, jobID: job.jobID, readerID: reader)
                try await artworkCondition { store.artworkPaths[key] != nil || store.artworkErrors[key] != nil }
                #expect(store.artworkPaths[key] != nil && store.artworkErrors[key] == nil, "New admission must wait for prior history release, never fail capacity.")
                store.endArtworkRead(reader)
            }
            #expect(store.artworkPreviewRetention.files == 1)
            var state = try await store.worker.request("workspace.getSnapshot")
            for _ in 0..<100 where state["artworkCache"]["leases"].intValue > 1 {
                try await Task.sleep(for: .milliseconds(5)); state = try await store.worker.request("workspace.getSnapshot")
            }
            #expect(state["artworkCache"]["leases"].intValue == 1 && state["artworkCache"]["files"].intValue <= 2)
            for (url, bytes) in originals { #expect(try Data(contentsOf: url) == bytes) }
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func canceledArtworkPreviewReleasesBeforeLateResultAndNeverAdoptsIt() async throws {
        _ = NSApplication.shared
        let fixture = try ArtworkLeasePipeFixture(mode: "hold-result"); defer { fixture.remove() }
        let store = fixture.makeStore(defaults: preferences.defaults)
        do {
            await store.start()
            let job = try #require(store.selectedJob), artwork = try #require(job.artwork.first)
            let key = store.artworkKey(artwork, jobID: job.jobID)
            store.loadArtwork(artwork, jobID: job.jobID, scope: "detail")
            var state = try await fixture.waitForState(store.worker) { $0["pendingResult"].boolValue }
            let lease = try #require(state["previews"].arrayValue.first?["leaseId"].stringValue)
            #expect(state["activeLeases"].arrayValue == [.string(lease)] && store.artworkPaths[key] == nil)
            store.selectNavigation(["other"])
            state = try await fixture.waitForState(store.worker) { $0["releases"].arrayValue.contains(.string(lease)) }
            #expect(state["pendingResult"].boolValue && state["activeLeases"].arrayValue.isEmpty, "Cancellation must release the known lease before the held response arrives.")
            #expect(store.artworkPaths[key] == nil)
            _ = try await store.worker.request("fixture.complete")
            state = try await fixture.waitForState(store.worker) { $0["releases"].arrayValue.filter { $0 == .string(lease) }.count >= 2 }
            #expect(state["completed"].boolValue && !state["pendingResult"].boolValue)
            #expect(state["activeLeases"].arrayValue.isEmpty && !state["cancellations"].arrayValue.isEmpty)
            #expect(store.selectedID == "other" && store.artworkPaths[key] == nil && store.artworkErrors[key] == nil)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func missingArtworkPayloadRequestsNewLeaseAndRebuildsTheSameURL() async throws {
        _ = NSApplication.shared
        let fixture = try ArtworkLeasePipeFixture(mode: "ordinary"); defer { fixture.remove() }
        let store = fixture.makeStore(defaults: preferences.defaults)
        do {
            await store.start()
            let job = try #require(store.selectedJob), artwork = try #require(job.artwork.first)
            let key = store.artworkKey(artwork, jobID: job.jobID)
            store.loadArtwork(artwork, jobID: job.jobID)
            try await artworkCondition { store.artworkPaths[key] != nil }
            let originalURL = try #require(store.artworkPaths[key])
            let originalPayload = try Data(contentsOf: originalURL)
            var state = try await fixture.state(store.worker)
            let originalLease = try #require(state["previews"].arrayValue.first?["leaseId"].stringValue)
            #expect(state["activeLeases"].arrayValue == [.string(originalLease)])

            // Simulate system/user cleanup of generated cache only. The registered
            // source artwork, video and NFO must survive this recovery unchanged.
            #expect(originalURL == fixture.preview.resolvingSymlinksInPath())
            try FileManager.default.removeItem(at: originalURL)
            #expect(!FileManager.default.fileExists(atPath: originalURL.path))
            store.loadArtwork(artwork, jobID: job.jobID)
            #expect(store.artworkPaths[key] == nil && store.artworkDimensions[key] == nil)
            try await artworkCondition { store.artworkPaths[key] != nil }
            state = try await fixture.waitForState(store.worker) {
                $0["previews"].arrayValue.count == 2 && $0["releases"].arrayValue.contains(.string(originalLease))
            }
            let renewedLease = try #require(state["previews"].arrayValue.last?["leaseId"].stringValue)
            #expect(UUID(uuidString: renewedLease) != nil && renewedLease != originalLease)
            #expect(state["activeLeases"].arrayValue == [.string(renewedLease)])
            #expect(store.artworkPaths[key] == originalURL && store.artworkErrors[key] == nil)
            #expect(store.artworkDimensions[key] == CGSize(width: 32, height: 24))
            #expect(try Data(contentsOf: originalURL) == originalPayload)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func artworkPreviewWithWrongLeaseEchoIsRejectedAndReleased() async throws {
        _ = NSApplication.shared
        let fixture = try ArtworkLeasePipeFixture(mode: "wrong-lease"); defer { fixture.remove() }
        let store = fixture.makeStore(defaults: preferences.defaults)
        do {
            await store.start()
            let job = try #require(store.selectedJob), artwork = try #require(job.artwork.first)
            let key = store.artworkKey(artwork, jobID: job.jobID)
            store.loadArtwork(artwork, jobID: job.jobID)
            let state = try await fixture.waitForState(store.worker) { !$0["releases"].arrayValue.isEmpty }
            let lease = try #require(state["previews"].arrayValue.first?["leaseId"].stringValue)
            #expect(UUID(uuidString: lease) != nil)
            #expect(state["releases"].arrayValue.contains(.string(lease)) && state["activeLeases"].arrayValue.isEmpty)
            #expect(store.artworkPaths[key] == nil && store.artworkErrors[key] != nil)
            #expect(try fixture.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    private func artworkCondition(_ predicate: () -> Bool) async throws {
        for _ in 0..<400 {
            if predicate() { return }
            try await Task.sleep(for: .milliseconds(5))
        }
        throw RPCFailure(code: -1, message: "Synthetic artwork did not reach the expected state.")
    }
    @Test(.enabled(if: ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"] != nil))
    func previewConfirmsSidecarReplacementAndQuickSaveCannotBypassVideoConflicts() async throws {
        _ = NSApplication.shared
        let old = preferences.defaults.object(forKey: "skipSavePreview")
        defer { if let old { preferences.defaults.set(old, forKey: "skipSavePreview") } else { preferences.defaults.removeObject(forKey: "skipSavePreview") } }
        let path = try #require(ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"])
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("JML quick-save 合成 \(UUID())")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let video = directory.appendingPathComponent("DEMO-991.mp4"), bytes = Data("Synthetic unchanged video".utf8)
        try bytes.write(to: video)
        let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            let initialized = try await store.worker.start(executable: URL(fileURLWithPath: path), arguments: ["--data-root", directory.appendingPathComponent("state").path])
            store.ready = true; store.capabilities = initialized["capabilities"]
            _ = try await store.waitOperation(try await store.worker.request("workspace.importInputs", params: .object(["paths": .array([.string(video.path)]), "recursive": .bool(false)])))
            try await store.refresh()
            var job = try #require(store.selectedJob)
            store.checkedJobIDs = [job.jobID]
            store.edit("title", value: "Saved through a checked plan", job: job)
            store.skipSavePreview = false; store.saveActionTargets(); try await idle(store)
            #expect(store.preview?.canExecute == true && store.savedOutputs.isEmpty)
            #expect(!FileManager.default.fileExists(atPath: directory.appendingPathComponent("DEMO-991.nfo").path))
            store.preview = nil
            store.skipSavePreview = true; store.saveActionTargets(); try await idle(store)
            #expect(store.preview == nil && !store.operationHadProblems)
            let nfo = try #require(store.savedOutputs.first { URL(fileURLWithPath: $0).pathExtension == "nfo" })
            let saved = try Data(contentsOf: URL(fileURLWithPath: nfo))
            #expect(String(decoding: saved, as: UTF8.self).contains("Saved through a checked plan"))
            #expect(try Data(contentsOf: video) == bytes)
            job = try #require(store.selectedJob)
            store.edit("title", value: "Reviewed replacement", job: job)
            store.skipSavePreview = false; store.saveActionTargets(); try await idle(store)
            #expect(store.preview?.canExecute == true, "The preview itself is the replacement confirmation; no extra checkbox is required.")
            #expect(try Data(contentsOf: URL(fileURLWithPath: nfo)) == saved)
            store.preview = nil // Cancel keeps edits and leaves disk untouched.
            store.saveActionTargets(); try await idle(store)
            store.save(); store.previewDidDismiss(); try await idle(store)
            #expect(try String(contentsOfFile: nfo, encoding: .utf8).contains("Reviewed replacement"))
            job = try #require(store.selectedJob)
            store.edit("title", value: "Explicit quick replacement", job: job)
            store.skipSavePreview = true; store.saveActionTargets(); try await idle(store)
            #expect(store.preview == nil && !store.operationHadProblems)
            let quickSaved = try Data(contentsOf: URL(fileURLWithPath: nfo))
            #expect(String(decoding: quickSaved, as: UTF8.self).contains("Explicit quick replacement"))
            let root = directory.appendingPathComponent("destination"), existing = root.appendingPathComponent("DEMO-991/DEMO-991.mp4")
            try FileManager.default.createDirectory(at: existing.deletingLastPathComponent(), withIntermediateDirectories: true)
            let targetBytes = Data("Other synthetic video must never be overwritten".utf8); try targetBytes.write(to: existing)
            store.targetMode = "CustomRootNumberFolder"; store.customRootDirectory = root.path; store.renameVideo = true
            store.saveActionTargets(); try await idle(store)
            #expect(store.preview?.canExecute == false, "Skip-preview cannot bypass a real video collision.")
            #expect(try Data(contentsOf: URL(fileURLWithPath: nfo)) == quickSaved)
            #expect(try Data(contentsOf: existing) == targetBytes)
            #expect(try Data(contentsOf: video) == bytes)
            store.preview = nil
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test(.enabled(if: ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"] != nil))
    func sampleSelectionAndSnapshotRefreshReuseLoadedPreviewsAndLocalSourceRestoresFields() async throws {
        _ = NSApplication.shared
        let executable = try #require(ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"])
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("JML stable artwork \(UUID())")
        try FileManager.default.createDirectory(at: directory.appendingPathComponent("extrafanart"), withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let video = directory.appendingPathComponent("DEMO-994.mp4"), nfo = directory.appendingPathComponent("movie.nfo")
        try Data("Synthetic original video".utf8).write(to: video)
        let xml = "<movie><id>DEMO-994</id><title>Local source title</title><customNode keep=\"yes\">untouched</customNode></movie>"
        try Data(xml.utf8).write(to: nfo)
        let bitmap = try #require(NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 32, pixelsHigh: 24, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 128, bitsPerPixel: 32))
        memset(bitmap.bitmapData, 127, bitmap.bytesPerRow * bitmap.pixelsHigh)
        let png = try #require(bitmap.representation(using: .png, properties: [:]))
        for name in ["poster.png", "fanart.png", "extrafanart/fanart1.png"] { try png.write(to: directory.appendingPathComponent(name)) }
        let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            let initialized = try await store.worker.start(executable: URL(fileURLWithPath: executable), arguments: ["--data-root", directory.appendingPathComponent("state").path])
            store.ready = true; store.capabilities = initialized["capabilities"]
            _ = try await store.waitOperation(try await store.worker.request("workspace.importInputs", params: .object(["paths": .array([.string(video.path)]), "recursive": .bool(false)])))
            try await store.refresh()
            var job = try #require(store.selectedJob)
            store.checkedJobIDs = [job.jobID]
            #expect(job.reviewSources == ["local"])
            for art in job.artwork { store.loadArtwork(art, jobID: job.jobID) }
            for _ in 0..<300 where store.artworkPaths.count < job.artwork.count { try await Task.sleep(for: .milliseconds(10)) }
            #expect(store.artworkPaths.count == 3)
            let paths = store.artworkPaths, dimensions = store.artworkDimensions
            let sample = try #require(job.artwork.first { $0["kind"].stringValue == "sample" })
            let oldRevision = job.reviewRevision
            var busyTransitions: [Bool] = []
            let busy = store.$working.dropFirst().sink { busyTransitions.append($0) }
            store.selectArtworkSource("local", jobID: job.jobID)
            #expect(!store.working && store.hasPendingArtworkSelections)
            // An immediate All Images choice must survive the older source ACK.
            store.selectArtworkSource("", jobID: job.jobID)
            try await idle(store)
            #expect(store.artworkSource(try #require(store.selectedJob)).isEmpty)
            #expect(store.artworkPaths == paths && busyTransitions.isEmpty)
            job = try #require(store.selectedJob)
            store.selectArtwork(sample, jobID: job.jobID, selected: !sample["selected"].boolValue)
            #expect(!store.working && store.hasPendingArtworkSelections)
            #expect(store.artworkSelected(sample, jobID: job.jobID) == !sample["selected"].boolValue)
            try await idle(store)
            #expect(busyTransitions.isEmpty, "A sample checkbox must not disable and flash the entire workspace.")
            for n in 0..<12 { store.selectArtwork(sample, jobID: job.jobID, selected: n % 2 == 0) }
            #expect(!store.artworkSelected(sample, jobID: job.jobID))
            try await idle(store)
            #expect(store.selectedJob?.artwork.first(where: { $0["kind"].stringValue == "sample" })?["selected"].boolValue == false)
            #expect(store.errorMessage == nil && busyTransitions.isEmpty)
            busy.cancel()
            // Applying a gallery choice and the choice of files to write are independent.
            job = try #require(store.selectedJob)
            store.applyGallery(job: job, coverID: "", sampleIDs: [sample.artworkIdentity]) {}
            try await idle(store)
            job = try #require(store.selectedJob)
            #expect(job.artwork.first(where: { $0.artworkIdentity == sample.artworkIdentity })?["selected"].boolValue == true)
            #expect(!store.writeSamples && !store.replaceLocalSamples)
            store.writeSamples = true
            store.replaceLocalSamples = true
            store.applyGallery(job: job, coverID: "", sampleIDs: []) {}
            try await idle(store)
            job = try #require(store.selectedJob)
            #expect(job.artwork.first(where: { $0.artworkIdentity == sample.artworkIdentity })?["selected"].boolValue == false)
            #expect(store.writeSamples && store.replaceLocalSamples)
            // A save requested immediately after a queued toggle waits for its
            // acknowledgement, and previews the latest revision.
            store.selectArtwork(sample, jobID: job.jobID, selected: true)
            store.saveActionTargets(); try await idle(store)
            #expect(store.preview != nil && store.errorMessage == nil)
            store.preview = nil
            job = try #require(store.selectedJob)
            #expect(job.reviewRevision > oldRevision)
            #expect(store.artworkPaths == paths && store.artworkDimensions == dimensions)
            try await store.refresh()
            #expect(store.artworkPaths == paths && store.artworkDimensions == dimensions)
            store.edit("title", value: "Recoverable manual edit", job: job)
            #expect(store.reviewSource(job).isEmpty)
            store.selectReviewSource("local", jobID: job.jobID); try await idle(store)
            job = try #require(store.selectedJob)
            #expect(job.metadata["title"].stringValue == "Local source title")
            #expect(job.candidates.contains { $0["source"].stringValue == "manual" && $0["value"].stringValue == "Recoverable manual edit" })
            #expect(store.artworkPaths == paths)
            #expect(try String(contentsOf: nfo, encoding: .utf8) == xml)
            #expect(try String(contentsOf: video, encoding: .utf8) == "Synthetic original video")
            // A rejected checkbox must not be silently followed by a save.
            _ = try await store.worker.request("jobs.applyEdits", params: .object([
                "jobId": .string(job.jobID), "expectedReviewRevision": .number(Double(job.reviewRevision)),
                "edits": .object(["title": .string("A newer review outside the stale UI")])
            ]))
            store.selectArtwork(sample, jobID: job.jobID, selected: false)
            store.saveActionTargets(); try await idle(store)
            #expect(store.preview == nil && store.errorMessage != nil)
            #expect(try String(contentsOf: nfo, encoding: .utf8) == xml)
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }

    @Test func checkAllAndOverviewNeverChangeTheViewedMovieOrDrafts() {
        _ = NSApplication.shared
        let store = WorkspaceStore(defaults: preferences.defaults)
        store.jobs = ["a", "b", "c"].map { MovieJobSnapshot(.object(["jobId": .string($0), "reviewRevision": .number(9), "metadata": .object(["id": .string("DEMO-" + $0), "title": .string("Title " + $0)])])) }
        store.ready = true; store.capabilities = .object(["batchSave": .bool(true)])
        store.selectNavigation(["b"]); store.drafts["b"] = ["title": "Unsaved current title"]
        let drafts = store.drafts
        store.searchText = "Title a"
        #expect(store.visibleJobs.count == 1)
        #expect(store.actionTargetJobs.map(\.jobID) == ["b"] && store.canPreviewActionTargets)
        store.showBatchOverview()
        #expect(store.showingBatchOverview && !store.canSearchActionTargets && !store.canPreviewActionTargets)
        store.toggleAllChecks()
        #expect(store.allMoviesChecked && store.actionTargetJobs.map(\.jobID) == ["a", "b", "c"])
        store.selectNavigation(["c"])
        #expect(!store.showingBatchOverview && store.actionTargetJobs.map(\.jobID) == ["c"])
        store.showBatchOverview()
        store.setChecked("b", checked: false)
        #expect(store.actionTargetJobs.map(\.jobID) == ["a", "c"] && store.selectedID == "c")
        store.setAllChecks(false)
        #expect(store.showingBatchOverview && !store.canPreviewActionTargets && store.drafts == drafts)
        store.working = true; store.toggleAllChecks(); store.setChecked("a", checked: true)
        #expect(store.checkedJobIDs.isEmpty)
        #expect(store.jobs.map(\.reviewRevision) == [9, 9, 9])
    }

    @Test(.enabled(if: ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"] != nil))
    func checkedBatchSaveExcludesViewedThirdMovieAndKeepsItsDraftAndNfo() async throws {
        _ = NSApplication.shared
        let executable = try #require(ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"])
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("JML checked batch \(UUID())")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        var videos: [URL] = [], nfos: [URL] = [], originals: [Data] = []
        for i in 1...3 {
            let folder = directory.appendingPathComponent("DEMO-99\(i)")
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            let video = folder.appendingPathComponent("DEMO-99\(i).mp4"), nfo = folder.appendingPathComponent("movie.nfo")
            try Data("Unchanged synthetic video \(i)".utf8).write(to: video)
            let xml = Data("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<movie custom=\"kept\"><id>DEMO-99\(i)</id><title>Original \(i)</title><customNode>untouched</customNode><uniqueid type=\"javnumber\" default=\"true\">DEMO-99\(i)</uniqueid></movie>".utf8)
            try xml.write(to: nfo); videos.append(video); nfos.append(nfo); originals.append(xml)
        }
        let oldSkip = preferences.defaults.object(forKey: "skipSavePreview")
        defer { if let oldSkip { preferences.defaults.set(oldSkip, forKey: "skipSavePreview") } else { preferences.defaults.removeObject(forKey: "skipSavePreview") } }
        let store = WorkspaceStore(defaults: preferences.defaults); store.skipSavePreview = false; store.includeIDInTitle = false
        do {
            let initResult = try await store.worker.start(executable: URL(fileURLWithPath: executable), arguments: ["--data-root", directory.appendingPathComponent("state").path])
            store.ready = true; store.capabilities = initResult["capabilities"]
            _ = try await store.waitOperation(try await store.worker.request("workspace.importInputs", params: .object(["paths": .array(videos.map { .string($0.path) }), "recursive": .bool(false)])))
            try await store.refresh()
            let jobs = store.jobs, third = try #require(jobs.last)
            for (i, job) in jobs.enumerated() { store.edit("title", value: i < 2 ? "Checked \(i+1)" : "Unmarked draft stays", job: job) }
            store.checkedJobIDs = Set(jobs.prefix(2).map(\.jobID)); store.selectNavigation([third.jobID])
            store.showBatchOverview()
            store.saveActionTargets(); try await idle(store)
            #expect(store.preview?.jobIDs == Array(jobs.prefix(2).map(\.jobID)))
            #expect(store.preview?.canExecute == true)
            for i in 0..<3 { #expect(try Data(contentsOf: nfos[i]) == originals[i]) }
            store.preview = nil
            store.saveActionTargets(); try await idle(store)
            #expect(store.preview?.canExecute == true && store.preview?.jobIDs.count == 2)
            store.save(); store.previewDidDismiss(); try await idle(store)
            #expect(store.operationResults.count == 2 && !store.operationHadProblems)
            for i in 0..<2 {
                let expected = String(decoding: originals[i], as: UTF8.self).replacingOccurrences(of: "<title>Original \(i+1)</title>", with: "<title>Checked \(i+1)</title>")
                let actual = try String(contentsOf: nfos[i], encoding: .utf8)
                #expect(actual == expected)
            }
            #expect(try Data(contentsOf: nfos[2]) == originals[2])
            #expect(store.selectedID == third.jobID && store.drafts[third.jobID]?["title"] == "Unmarked draft stays")
            #expect(store.jobs.last?.reviewRevision == third.reviewRevision)
            for i in 0..<3 { #expect(try String(contentsOf: videos[i], encoding: .utf8) == "Unchanged synthetic video \(i+1)") }
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }

    private func idle(_ store: WorkspaceStore) async throws {
        await store.waitForArtworkSelections()
        for _ in 0..<400 where store.working { try await Task.sleep(for: .milliseconds(5)) }
        #expect(!store.working)
    }
    @Test func nativeSheetLifecyclePublishesActionRecoveryAndForwardsTheOriginalDelegate() async throws {
        _ = NSApplication.shared
        let store = WorkspaceStore(defaults: preferences.defaults)
        store.jobs = [MovieJobSnapshot(.object(["jobId": .string("review"), "reviewRevision": .number(17), "hasFailedSources": .bool(true), "metadata": .object(["id": .string("DEMO-001")])]))]
        store.ready = true; store.capabilities = .object(["batchSave": .bool(true), "manualBrowserImport": .bool(true), "discoverInputs": .bool(true)])
        store.selectNavigation(["review"]); store.checkedJobIDs = ["review"]; store.drafts["review"] = ["title": "Keep the current review"]
        let window = NSWindow(contentRect: NSRect(x: -10000, y: -10000, width: 420, height: 300), styleMask: [.titled], backing: .buffered, defer: false)
        let sheet = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 240, height: 100), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false; sheet.isReleasedWhenClosed = false
        let previous = SheetLifecycleDelegate(), coordinator = WindowBridge.Coordinator(store: store)
        coordinator.previousDelegate = previous; window.delegate = coordinator; store.workspaceWindow = window
        var transitions: [Bool] = []
        let subscription = store.$workspaceSheetPresented.dropFirst().sink { transitions.append($0) }
        defer {
            subscription.cancel()
            if window.attachedSheet != nil { window.endSheet(sheet) }
            window.delegate = nil; sheet.orderOut(nil); window.orderOut(nil); sheet.close(); window.close()
        }
        #expect(store.canImportFiles && store.canRetrySources && store.canSearchActionTargets && store.canPreviewActionTargets && store.canClearQueue && store.canOpenBrowser)
        var completed = false
        window.beginSheet(sheet) { _ in completed = true }
        for _ in 0..<100 where !store.workspaceSheetPresented { try await Task.sleep(for: .milliseconds(10)) }
        #expect(window.attachedSheet === sheet && store.workspaceSheetPresented)
        #expect(!store.canImportFiles && !store.canRetrySources && !store.canSearchActionTargets && !store.canPreviewActionTargets && !store.canClearQueue && !store.canOpenBrowser)
        window.endSheet(sheet)
        for _ in 0..<200 where store.workspaceSheetPresented || !completed { try await Task.sleep(for: .milliseconds(10)) }
        #expect(completed && !store.workspaceSheetPresented)
        #expect(transitions == [true, false] && previous.events == ["begin", "end"])
        #expect(store.canImportFiles && store.canRetrySources && store.canSearchActionTargets && store.canPreviewActionTargets && store.canClearQueue && store.canOpenBrowser, "Ending the actual AppKit sheet restores actions without another navigation or model edit.")
        #expect(store.selectedID == "review" && store.jobs.first?.reviewRevision == 17 && store.drafts["review"]?["title"] == "Keep the current review")
    }
    @Test func editorCommandsFollowCurrentMovieAndBatchCommandsFollowChecks() {
        _ = NSApplication.shared
        let store = WorkspaceStore(defaults: preferences.defaults)
        #expect(!store.inspectorVisible)
        store.jobs = ["a", "c", "unknown"].map { id in MovieJobSnapshot(.object(["jobId": .string(id), "reviewRevision": .number(7), "hasFailedSources": .bool(true), "metadata": .object(["id": .string(id == "unknown" ? "" : "DEMO-101")])])) }
        store.ready = true; store.capabilities = .object(["batchSave": .bool(true), "manualBrowserImport": .bool(true), "discoverInputs": .bool(true)])
        store.selectNavigation(["a"])
        store.checkedJobIDs = ["c"]
        #expect(store.actionTargetScope == "current" && store.actionTargetJobs.map(\.jobID) == ["a"])
        #expect(store.canSearchActionTargets && store.canPreviewActionTargets && store.canOpenBrowser)
        store.showBatchOverview()
        #expect(store.actionTargetScope == "checked" && store.actionTargetJobs.map(\.jobID) == ["c"])
        #expect(!store.canOpenBrowser && !store.canRetrySources)
        store.selectNavigation(["unknown"])
        #expect(!store.canSearchActionTargets && !store.canOpenBrowser)
        store.drafts["unknown"] = ["id": "DEMO-104"]
        #expect(store.canSearchActionTargets && store.canOpenBrowser && store.canRetrySources)
        store.statusUnconfirmed = true
        #expect(!store.canSearchActionTargets && !store.canPreviewActionTargets && !store.canClearQueue)
        store.statusUnconfirmed = false; store.preview = SavePreview(.object(["planId": .string("open-review")]))
        #expect(!store.canClearQueue && !store.canSearchActionTargets && !store.canOpenBrowser && !store.canImportFiles && !store.canRetrySources)
        #expect(store.jobs.map(\.reviewRevision) == [7, 7, 7])
    }
    @Test func pendingNavigationAndBatchSearchKeepTheirTargetsAndRevisions() async throws {
        _ = NSApplication.shared
        let f = try QueueInteractionFixture(); defer { f.remove() }; let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            _ = try await store.worker.start(executable: URL(fileURLWithPath: "/usr/bin/python3"), arguments: [f.script.path, f.jobs.path, f.cache.path])
            store.ready = true; store.capabilities = .object(["manualBrowserImport": .bool(true), "discoverInputs": .bool(true)])
            try await store.refresh(); store.selectNavigation(["a"])
            store.detailTab = "artwork"; store.artworkSourceByJob["b"] = "local"
            store.selectQueueNavigation(["b"]); store.searchActionTargets(); try await idle(store)
            #expect(store.detailTab == "metadata" && store.artworkSourceByJob["b"] == nil)
            var state = try await store.worker.request("fixture.state")
            #expect(state["searches"].arrayValue.last?["jobIds"].arrayValue == [.string("b")])
            store.checkedJobIDs = ["c"]; store.selectNavigation(["b", "a"]); store.showBatchOverview()
            store.searchActionTargets(); try await idle(store)
            state = try await store.worker.request("fixture.state")
            #expect(state["searches"].arrayValue.last?["jobIds"].arrayValue == [.string("c")])
            #expect(store.checkedJobIDs == ["c"])
            store.showingResults = true
            store.openBrowser()
            #expect(store.browser == nil && !store.working, "An open result sheet cannot silently replace its review.")
            store.showingResults = false; store.selectNavigation(["b"]); store.checkedJobIDs = ["b"]
            #expect(store.canImportFiles && store.canRetrySources)
            let browsing = BrowserSession(jobID: "b", response: .object(["targets": .array([]), "maximumHtmlBytes": .number(1024)]), store: store)
            store.browser = browsing
            store.openBrowser()
            store.chooseFiles(); await store.importPaths([f.video.path]); store.search(retry: true)
            #expect(!store.canImportFiles && !store.canRetrySources)
            #expect(store.browser === browsing && !store.working, "A shortcut cannot replace an existing browser review session.")
            store.browser = nil
            store.preview = SavePreview(.object(["planId": .string("reviewing-save")]))
            store.chooseFiles(); await store.importPaths([f.video.path]); store.search(retry: true)
            #expect(!store.working && store.preview?.planID == "reviewing-save", "Direct commands must preserve an open save review and its revision.")
            store.preview = nil
            state = try await store.worker.request("fixture.state")
            #expect(!state["methods"].arrayValue.contains(.string("browser.getTargets")))
            #expect(!state["methods"].arrayValue.contains(.string("workspace.discoverInputs")) && !state["methods"].arrayValue.contains(.string("jobs.retryFailedSources")))
            #expect(store.jobs.map(\.reviewRevision) == [11, 12, 13, 14])
            store.checkedJobIDs = ["unknown"]; store.selectNavigation(["unknown"])
            store.drafts["unknown"] = ["id": "DEMO-104"]
            store.searchActionTargets(); try await idle(store)
            state = try await store.worker.request("fixture.state")
            #expect(state["searches"].arrayValue.last?["jobIds"].arrayValue == [.string("unknown")])
            #expect(state["edits"].arrayValue.last?["expectedReviewRevision"].intValue == 14)
            #expect(store.jobs.first(where: { $0.jobID == "unknown" })?.reviewRevision == 15)
            let before = state["searches"].arrayValue.count
            store.selectQueueNavigation(["a"]); store.searchActionTargets(commit: { false })
            await withCheckedContinuation { c in DispatchQueue.main.async { c.resume() } }
            state = try await store.worker.request("fixture.state")
            #expect(state["searches"].arrayValue.count == before && store.selectedID == "unknown")
            store.showBatchOverview(); store.selectRecognized(); store.searchActionTargets(); try await idle(store)
            state = try await store.worker.request("fixture.state")
            #expect(state["searches"].arrayValue.last?["jobIds"].arrayValue == ["a", "b", "c", "unknown"].map(JSONValue.string))
            #expect(store.jobs.map(\.reviewRevision) == [11, 12, 13, 15])
            #expect(try f.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
    @Test func clearRequiresConfirmationAndCompleteAcknowledgement() async throws {
        _ = NSApplication.shared
        let f = try QueueInteractionFixture(); defer { f.remove() }; let store = WorkspaceStore(defaults: preferences.defaults)
        do {
            _ = try await store.worker.start(executable: URL(fileURLWithPath: "/usr/bin/python3"), arguments: [f.script.path, f.jobs.path, f.cache.path])
            store.ready = true; try await store.refresh(); store.selectNavigation(["a"])
            store.drafts["b"] = ["title": "Unflushed synthetic draft"]; store.checkedJobIDs = ["a", "b"]
            store.searchText = "Synthetic"; store.queueCategory = .issues; store.artworkPaths["a/cover"] = f.video
            let session = store.editorSession(field: "title", jobID: "a")
            let ids = store.jobs.map(\.jobID), drafts = store.drafts
            var confirms = 0
            #expect(store.requestClearQueue(confirm: { _, _ in confirms += 1; return true }, commit: { false }) == nil)
            #expect(confirms == 0)
            var confirmedCounts: [Int] = []
            let canceled = store.requestClearQueue(confirm: { n, dirty in confirms += 1; confirmedCounts = [n, dirty]; return false })
            #expect(canceled == nil && confirmedCounts == [4, 2])
            store.statusUnconfirmed = true
            #expect(store.requestClearQueue(confirm: { _, _ in confirms += 1; return true }) == nil)
            store.statusUnconfirmed = false; #expect(confirms == 1)
            #expect(store.requestClearQueue(confirm: { _, _ in store.drafts["b"]?["title"] = "Newer edit"; return true }) == nil)
            store.drafts = drafts
            var state = try await store.worker.request("fixture.state"); #expect(state["removals"].arrayValue.isEmpty)
            _ = try await store.worker.request("fixture.failRemoval", params: .object(["enabled": .bool(true)]))
            let rejected = try #require(store.requestClearQueue(confirm: { _, _ in true })); await rejected.value
            #expect(store.jobs.map(\.jobID) == ids && store.drafts == drafts && store.artworkPaths["a/cover"] == f.video)
            #expect(store.errorMessage != nil)
            _ = try await store.worker.request("fixture.failRemoval", params: .object(["enabled": .bool(false)]))
            _ = try await store.worker.request("fixture.holdRemoval", params: .object(["enabled": .bool(true)]))
            store.receive(.object(["method": .string("operation.progress"), "params": .object([
                "operationId": .string("old-progress"), "sequence": .number(1), "phase": .string("loadingArtworkPreview")
            ])]))
            #expect(store.operationProgressRetention.count == 1)
            let clearing = try #require(store.requestClearQueue(confirm: { _, _ in true }))
            for _ in 0..<100 { state = try await store.worker.request("fixture.state"); if state["pendingRemoval"].boolValue { break }; try await Task.sleep(for: .milliseconds(5)) }
            #expect(state["pendingRemoval"].boolValue)
            #expect(store.jobs.map(\.jobID) == ids && store.drafts == drafts, "A request is not an acknowledgement.")
            _ = try await store.worker.request("fixture.releaseRemoval"); await clearing.value
            #expect(store.jobs.isEmpty && store.drafts.isEmpty && store.navigationSelection.isEmpty && store.checkedJobIDs.isEmpty)
            #expect(store.selectedID == nil && store.artworkPaths.isEmpty && store.searchText.isEmpty && store.queueCategory == .all)
            #expect(store.editorSession(field: "title", jobID: "a") !== session)
            #expect(!store.canClearQueue && store.preview == nil && store.viewerArtwork.isEmpty)
            #expect(store.operationProgressRetention.count == 0 && store.operationProgressRetention.bytes == 0)
            state = try await store.worker.request("fixture.state")
            #expect(state["removals"].arrayValue.count == 2)
            #expect(state["removals"].arrayValue.allSatisfy { $0["jobIds"].arrayValue == ids.map(JSONValue.string) })
            #expect(state["methods"].arrayValue.allSatisfy { ["initialize", "workspace.getSnapshot", "jobs.remove", "fixture.state", "fixture.failRemoval", "fixture.holdRemoval", "fixture.releaseRemoval"].contains($0.stringValue) })
            #expect(try f.mediaUnchanged())
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }
}

@MainActor private final class SheetLifecycleDelegate: NSObject, NSWindowDelegate {
    var events: [String] = []
    func windowWillBeginSheet(_ notification: Notification) { events.append("begin") }
    func windowDidEndSheet(_ notification: Notification) { events.append("end") }
}

private struct ArtworkLeasePipeFixture {
    let directory: URL, script: URL, preview: URL, video: URL, nfo: URL, sourceImage: URL
    private let videoBytes = Data("SYNTHETIC LEASE TEST VIDEO".utf8)
    private let nfoBytes = Data("<movie><title>Unchanged lease fixture</title></movie>".utf8)
    private let sourceImageBytes = Data("SYNTHETIC ORIGINAL ARTWORK SOURCE".utf8)
    init(mode: String) throws {
        directory = FileManager.default.temporaryDirectory.appendingPathComponent("JML artwork lease 合成 \(UUID())")
        let cache = directory.appendingPathComponent("cache")
        try FileManager.default.createDirectory(at: cache, withIntermediateDirectories: true)
        script = directory.appendingPathComponent("engine.py")
        preview = cache.appendingPathComponent("preview.png")
        video = directory.appendingPathComponent("DEMO-001.mp4")
        nfo = directory.appendingPathComponent("movie.nfo")
        sourceImage = directory.appendingPathComponent("source-poster.png")
        try Data("Synthetic cache bytes; no decoder is invoked by this pipe test".utf8).write(to: preview)
        try videoBytes.write(to: video); try nfoBytes.write(to: nfo); try sourceImageBytes.write(to: sourceImage)
        try mode.write(to: directory.appendingPathComponent("mode"), atomically: true, encoding: .utf8)
        let source = #"""
import json,sys
from pathlib import Path
root=Path(sys.argv[1]);mode=(root/'mode').read_text();previews=[];releases=[];active=set();cancellations=[];pending=[];completed=False
jobs=[{'jobId':'review','reviewRevision':1,'metadata':{'id':'DEMO-001','title':'Synthetic lease review'},'videoPaths':[str(root/'DEMO-001.mp4')],'localNfoPath':str(root/'movie.nfo'),'artwork':[{'artworkId':'cover','kind':'fanart','source':'local','selected':True,'contentKey':'unchanged-content'}]}, {'jobId':'other','reviewRevision':1,'metadata':{'id':'DEMO-002','title':'Other review'},'videoPaths':[],'artwork':[]}]
if mode=='history':
 jobs=[{'jobId':'history-'+str(i),'reviewRevision':1,'metadata':{'id':'DEMO-'+str(i),'title':'Synthetic history '+str(i)},'videoPaths':[str(root/'DEMO-001.mp4')],'artwork':[{'artworkId':'cover','kind':'fanart','source':'local','selected':True,'contentKey':'content-'+str(i)}]} for i in range(8)]
def emit(id,result):print(json.dumps({'jsonrpc':'2.0','id':id,'result':result}),flush=True)
def result():
 lease=previews[-1]['leaseId']
 path=root/'cache'/((previews[-1]['jobId']+'.png') if mode=='history' else 'preview.png')
 if not path.exists():path.write_bytes(b'Synthetic cache bytes; no decoder is invoked by this pipe test')
 return {'leaseId':'wrong-lease-echo' if mode=='wrong-lease' else lease,'path':str(path),'width':32,'height':24,'isLowResolution':mode=='history'}
for line in sys.stdin:
 r=json.loads(line);id=r['id'];m=r['method'];p=r['params']
 if m=='initialize':emit(id,{'protocolVersion':1,'cacheRoot':str(root/'cache'),'capabilities':{'artworkPreviewLeases':True}})
 elif m=='preferences.get':emit(id,{'logRoot':str(root),'dataRoot':str(root/'state')})
 elif m=='workspace.getSnapshot':emit(id,{'jobs':jobs,'activeOperations':[],'recoveryWarnings':[]})
 elif m=='artwork.getPreview':
  assert p['async'] is True and p['leaseId'];previews.append(p);active.add(p['leaseId']);completed=mode!='hold-result';emit(id,{'operationId':'preview-operation'})
 elif m=='operations.get':
  if completed:emit(id,{'status':'completed','result':result()})
  else:pending.append(id)
 elif m=='artwork.releasePreview':
  releases.append(p['leaseId']);active.discard(p['leaseId']);emit(id,{'released':True})
 elif m=='operations.cancel':cancellations.append(p['operationId']);emit(id,{'accepted':True})
 elif m=='fixture.complete':
  completed=True
  for old in pending:emit(old,{'status':'completed','result':result()})
  pending.clear();emit(id,{'completed':True})
 elif m=='fixture.bumpRevision':jobs[0]['reviewRevision']+=1;jobs[0]['metadata']['title']='Updated metadata, identical image';emit(id,{'ok':True})
 elif m=='fixture.bumpContent':jobs[0]['reviewRevision']+=1;jobs[0]['artwork'][0]['contentKey']+='-changed';emit(id,{'ok':True})
 elif m=='fixture.state':emit(id,{'previews':previews,'releases':releases,'activeLeases':sorted(active),'cancellations':cancellations,'pendingResult':bool(pending),'completed':completed})
 elif m=='jobs.remove':
  ids=p.get('jobIds') or [p['jobId']];jobs=[j for j in jobs if j['jobId']not in ids];emit(id,{'removed':True,'removedIds':ids,'removedCount':len(ids)})
 elif m=='shutdown':emit(id,{'shutdown':True});break
 else:raise Exception('Unexpected lease fixture method '+m)
"""#
        try source.write(to: script, atomically: true, encoding: .utf8)
    }
    @MainActor func makeStore(defaults: UserDefaults) -> WorkspaceStore {
        WorkspaceStore(engineExecutable: { URL(fileURLWithPath: "/usr/bin/python3") }, engineArguments: [script.path, directory.path], defaults: defaults)
    }
    func state(_ worker: WorkerClient) async throws -> JSONValue { try await worker.request("fixture.state") }
    @MainActor func waitForState(_ worker: WorkerClient, matching predicate: (JSONValue) -> Bool) async throws -> JSONValue {
        for _ in 0..<400 {
            let current = try await state(worker)
            if predicate(current) { return current }
            try await Task.sleep(for: .milliseconds(5))
        }
        throw RPCFailure(code: -1, message: "The synthetic artwork lease fixture did not reach the expected state.")
    }
    func mediaUnchanged() throws -> Bool {
        try Data(contentsOf: video) == videoBytes && Data(contentsOf: nfo) == nfoBytes && Data(contentsOf: sourceImage) == sourceImageBytes
    }
    func remove() { try? FileManager.default.removeItem(at: directory) }
}

private struct QueueInteractionFixture {
    let directory: URL, script: URL, jobs: URL, cache: URL, video: URL, nfo: URL
    private let videoBytes = Data("Synthetic unchanged video".utf8), nfoBytes = Data("<movie><unknown>Keep</unknown></movie>".utf8)
    init() throws {
        directory = FileManager.default.temporaryDirectory.appendingPathComponent("JavMetaLite interaction 合成 \(UUID())")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        script = directory.appendingPathComponent("engine.py"); jobs = directory.appendingPathComponent("jobs.json"); cache = directory.appendingPathComponent("cache"); video = directory.appendingPathComponent("synthetic.mp4"); nfo = directory.appendingPathComponent("movie.nfo")
        try FileManager.default.createDirectory(at: cache, withIntermediateDirectories: true)
        try videoBytes.write(to: video); try nfoBytes.write(to: nfo)
        var initial: [[String: Any]] = []
        for (index, id) in ["a", "b", "c", "unknown"].enumerated() {
            let metadata = ["id": id == "unknown" ? "" : "DEMO-10\(index + 1)", "title": "Synthetic " + id]
            initial.append(["jobId": id, "reviewRevision": index + 11, "metadata": metadata, "busy": false, "hasFailedSources": id == "b", "hasUnsavedChanges": id == "a", "videoPaths": [video.path], "searchAttempts": id == "b" ? [["source": "libredmm", "success": false]] : []])
        }
        try JSONSerialization.data(withJSONObject: initial).write(to: jobs)
        let source = #"""
import json,sys
jobs=json.load(open(sys.argv[1]));cache=sys.argv[2];searches=[];edits=[];removals=[];methods=[];failed=False;hold=False;pending=None
def emit(id,result):print(json.dumps({'jsonrpc':'2.0','id':id,'result':result}),flush=True)
def remove(id,p):
 global jobs
 ids=p.get('jobIds') or [p['jobId']];jobs=[j for j in jobs if j['jobId']not in ids];emit(id,{'removed':True,'removedIds':ids,'removedCount':len(ids)})
for line in sys.stdin:
 r=json.loads(line);id=r['id'];m=r['method'];p=r['params'];methods.append(m)
 if m=='initialize':emit(id,{'protocolVersion':1,'cacheRoot':cache})
 elif m=='workspace.getSnapshot':emit(id,{'jobs':jobs})
 elif m=='fixture.installJobs':jobs=p['jobs'];emit(id,{'ok':True})
 elif m=='jobs.applyEdits':
  edits.append(p);j=next(j for j in jobs if j['jobId']==p['jobId']);assert j['reviewRevision']==p['expectedReviewRevision'];j['metadata'].update(p['edits']);j['reviewRevision']+=1;j['hasUnsavedChanges']=True;emit(id,j)
 elif m in ('jobs.search','jobs.retryFailedSources'):searches.append(p);emit(id,{'operationId':'query-'+str(len(searches))})
 elif m=='operations.get':emit(id,{'status':'completed','result':{'warnings':[],'jobResults':[{'jobId':j,'status':'Completed'}for j in searches[-1]['jobIds']]}})
 elif m=='jobs.remove':
  removals.append(p)
  if failed:print(json.dumps({'jsonrpc':'2.0','id':id,'error':{'code':-32010,'message':'Synthetic busy rejection','data':{'reason':'JOB_BUSY'}}}),flush=True)
  elif hold:pending=(id,p)
  else:remove(id,p)
 elif m=='fixture.state':emit(id,{'searches':searches,'edits':edits,'removals':removals,'methods':methods,'pendingRemoval':pending is not None})
 elif m=='fixture.failRemoval':failed=p['enabled'];emit(id,{'ok':True})
 elif m=='fixture.holdRemoval':hold=p['enabled'];emit(id,{'ok':True})
 elif m=='fixture.releaseRemoval':
  if pending:remove(*pending);pending=None
  emit(id,{'ok':True})
 elif m=='shutdown':emit(id,{'shutdown':True});break
 else:raise Exception('Unexpected method '+m)
"""#
        try source.write(to: script, atomically: true, encoding: .utf8)
    }
    func mediaUnchanged() throws -> Bool { try Data(contentsOf: video) == videoBytes && Data(contentsOf: nfo) == nfoBytes }
    func remove() { try? FileManager.default.removeItem(at: directory) }
}

extension WorkspaceInteractionTests {
    @Test func liveReviewReferencePreservesDraftsWithoutGrantingExitOrReplayAuthority() throws {
        _ = NSApplication.shared
        let store = WorkspaceStore(defaults: preferences.defaults)
        store.ready = true
        store.update(.object(["jobId": .string("reference"), "reviewRevision": .number(7), "metadata": .object(["id": .string("DEMO-401"), "title": .string("Disk title")]), "videoPaths": .array([.string("/synthetic/DEMO-401.mp4")])]))
        store.drafts["reference"] = ["title": "Keep this unsent title"]
        store.checkedJobIDs = ["reference"]; store.selectNavigation(["reference"])
        let session = store.editorSession(field: "title", jobID: "reference")
        let before = store.drafts
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("JML review reference \(UUID())")
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        #expect(store.canExportReviewReference && !store.canEndExitedEngineSession)
        #expect(throws: (any Error).self) { try store.reviewRecoveryDocument() }
        let file = root.appendingPathComponent("review.json")
        try store.exportReviewReference(to: file)
        let document = try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: file))
        #expect(document["kind"].stringValue == "JavMetaLite.review-reference")
        #expect(!document["engineProcessExited"].boolValue && document["drafts"]["reference"]["title"].stringValue == before["reference"]?["title"])
        #expect(document["jobs"].arrayValue.first?["reviewRevision"] == .null)
        for key in ["planId", "verificationToken", "operationID", "operations", "plans"] { #expect(document[key] == .null) }
        #expect(throws: (any Error).self) { try store.exportReviewReference(to: root.appendingPathComponent("missing/review.json")) }
        #expect(store.drafts == before && store.checkedJobIDs == ["reference"] && store.editorSession(field: "title", jobID: "reference") === session)
        store.statusUnconfirmed = true
        #expect(!store.canExportReviewReference && !store.canEndExitedEngineSession)
        #expect(throws: (any Error).self) { try store.reviewReferenceDocument() }
    }

    @Test(arguments: ["verifyAck", "archivePoll"])
    func transactionRecoveryLostResponsesReconcileWithoutReplayingOrClearingDrafts(mode: String) async throws {
        _ = NSApplication.shared
        let fixture = try RecoveryInteractionFixture(mode: mode)
        defer { fixture.remove() }
        let store = fixture.makeStore(defaults: preferences.defaults)
        do {
            await store.start()
            #expect(store.ready)
            store.showingTransactionRecovery = true
            store.drafts["review"] = ["title": "Unsaved recovery draft"]
            store.checkedJobIDs = ["review"]
            let session = store.editorSession(field: "title", jobID: "review")
            store.reloadTransactionRecovery(); try await recoveryIdle(store)
            store.inspectTransactionRecovery("record"); try await recoveryIdle(store)
            if mode == "archivePoll" {
                #expect(store.transactionRecoveryInspection["canArchive"].boolValue)
                store.archiveVerifiedTransactionRecovery(); try await recoveryIdle(store)
            }
            #expect(store.statusUnconfirmed && store.errorMessage != nil)
            #expect(!store.canArchiveTransactionRecovery && !store.canExportReviewReference)
            if mode == "verifyAck" { #expect(store.operationID == nil) }
            else { #expect(store.operationID == "archive-operation") }
            _ = try await store.worker.request("fixture.complete")
            await store.checkStatus()?.value
            #expect(!store.statusUnconfirmed && !store.working && store.operationID == nil)
            #expect(store.errorMessage == nil)
            if mode == "verifyAck" {
                #expect(store.transactionRecoveryInspection["canArchive"].boolValue)
                #expect(store.transactionRecoveryInspection["verificationToken"].stringValue == "single-use-token")
            } else {
                #expect(store.transactionRecoveryRecords.isEmpty)
                #expect(store.transactionRecoveryMessage == tr("recoveryArchivedReimport"))
                #expect(store.jobs.first?.localNfoSaveBlocked == true)
            }
            #expect(store.drafts["review"]?["title"] == "Unsaved recovery draft" && store.checkedJobIDs == ["review"])
            #expect(store.editorSession(field: "title", jobID: "review") === session)
            let state = try await store.worker.request("fixture.state")
            let methods = state["methods"].arrayValue.map(\.stringValue)
            #expect(methods.filter { $0 == "recovery.verify" }.count == 1)
            #expect(methods.filter { $0 == "recovery.archive" }.count == (mode == "archivePoll" ? 1 : 0))
            #expect(!methods.contains("save.execute") && !methods.contains("jobs.applyEdits"))
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }

    @Test func transactionRecoveryCancellationKeepsDraftsAndNeverEnablesArchive() async throws {
        _ = NSApplication.shared
        let fixture = try RecoveryInteractionFixture(mode: "running")
        defer { fixture.remove() }
        let store = fixture.makeStore(defaults: preferences.defaults)
        do {
            await store.start(); store.showingTransactionRecovery = true
            store.drafts["review"] = ["title": "Cancel must retain this"]
            store.reloadTransactionRecovery(); try await recoveryIdle(store)
            store.inspectTransactionRecovery("record")
            for _ in 0..<200 where store.operationID == nil { try await Task.sleep(for: .milliseconds(5)) }
            #expect(store.working && store.operationID != nil)
            store.cancel(); try await recoveryIdle(store)
            #expect(!store.statusUnconfirmed && !store.canArchiveTransactionRecovery)
            #expect(store.transactionRecoveryInspection == .null && store.drafts["review"]?["title"] == "Cancel must retain this")
            let methods = try await store.worker.request("fixture.state")["methods"].arrayValue.map(\.stringValue)
            #expect(methods.contains("operations.cancel") && !methods.contains("recovery.archive"))
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }

    private func recoveryIdle(_ store: WorkspaceStore) async throws {
        for _ in 0..<1000 where store.working { try await Task.sleep(for: .milliseconds(5)) }
        #expect(!store.working)
    }
}

private struct RecoveryInteractionFixture {
    let directory: URL, script: URL
    init(mode: String) throws {
        directory = FileManager.default.temporaryDirectory.appendingPathComponent("JML recovery interaction \(UUID())")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        script = directory.appendingPathComponent("worker.py")
        try mode.write(to: directory.appendingPathComponent("mode"), atomically: true, encoding: .utf8)
        try #"""
import json,sys
from pathlib import Path
root=Path(sys.argv[1]);mode=(root/'mode').read_text();methods=[];op=None;released=False;archived=False
jobs=[{'jobId':'review','reviewRevision':1,'metadata':{'id':'DEMO-401','title':'Preserved review'},'videoPaths':[str(root/'DEMO-401.mp4')],'localNfoSaveBlocked':False}]
def emit(id,result):print(json.dumps({'jsonrpc':'2.0','id':id,'result':result}),flush=True)
def inspection():return {'recordPath':str(root/'record.json'),'outcome':'committed','canArchive':True,'verificationToken':'single-use-token','files':[],'issues':[],'mediaChanged':False,'requiresReimport':True}
for line in sys.stdin:
 r=json.loads(line);id=r['id'];m=r['method'];p=r['params'];methods.append(m)
 if m=='initialize':emit(id,{'protocolVersion':1,'capabilities':{'transactionRecovery':True}})
 elif m=='preferences.get':emit(id,{'logRoot':str(root),'dataRoot':str(root)})
 elif m=='workspace.getSnapshot':emit(id,{'jobs':jobs,'activeOperations':[op] if op and op['status']=='running' else [],'recoveryWarnings':[]})
 elif m=='recovery.list':emit(id,{'records':[] if archived else [{'recordId':'record','recordPath':str(root/'record.json'),'status':'completed'}],'nextOffset':None,'recoveryRoot':str(root)})
 elif m=='recovery.verify':
  op={'operationId':'verify-operation','readOnly':False,'status':'running','result':inspection()}
  if mode!='verifyAck':emit(id,{'operationId':op['operationId']})
 elif m=='recovery.archive':
  assert p['confirmed'] and p['verificationToken']=='single-use-token'
  archived=True;jobs[0]['localNfoSaveBlocked']=True;jobs[0]['reviewRevision']+=1
  op={'operationId':'archive-operation','readOnly':False,'status':'running','result':{'archived':True,'requiresReimport':True,'affectedJobIds':['review']}}
  emit(id,{'operationId':op['operationId']})
 elif m=='operations.get':
  if mode=='archivePoll' and op['operationId']=='archive-operation' and not released:continue
  if op['status']!='canceled' and (released or mode=='archivePoll'):op['status']='completed'
  emit(id,op)
 elif m=='operations.cancel':op['status']='canceled';emit(id,{'accepted':True})
 elif m=='fixture.complete':released=True;emit(id,{'ok':True})
 elif m=='fixture.state':emit(id,{'methods':methods})
 elif m=='shutdown':emit(id,{'shutdown':True});break
 else:raise Exception('Unexpected recovery fixture method '+m)
"""#.write(to: script, atomically: true, encoding: .utf8)
    }
    @MainActor func makeStore(defaults: UserDefaults) -> WorkspaceStore {
        WorkspaceStore(worker: WorkerClient(requestTimeout: .seconds(2)), engineExecutable: { URL(fileURLWithPath: "/usr/bin/python3") }, engineArguments: [script.path, directory.path], defaults: defaults)
    }
    func remove() { try? FileManager.default.removeItem(at: directory) }
}

extension WorkspaceInteractionTests {
    @Test(.enabled(if: ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"] != nil))
    func realWorkerRecoveryArchivePreservesDraftReferenceAndRequiresFreshAffectedBaseline() async throws {
        _ = NSApplication.shared
        let workerPath = try #require(ProcessInfo.processInfo.environment["JAVMETALITE_TEST_WORKER"])
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("JML native recovery 合成 \(UUID())")
        let incoming = root.appendingPathComponent("incoming"), other = root.appendingPathComponent("other")
        try FileManager.default.createDirectory(at: incoming, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: other, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let video = incoming.appendingPathComponent("DEMO-401.mp4"), nfo = incoming.appendingPathComponent("DEMO-401.nfo")
        let otherVideo = other.appendingPathComponent("DEMO-402.mp4"), otherNfo = other.appendingPathComponent("DEMO-402.nfo")
        let videoBytes = Data("Synthetic recovery movie".utf8)
        let otherBytes = Data("<movie><id>DEMO-402</id><title>Unrelated baseline</title></movie>".utf8)
        try videoBytes.write(to: video); try videoBytes.write(to: otherVideo)
        try Data("<movie><id>DEMO-401</id><title>Before</title><unknown keep=\"yes\">Preserve</unknown></movie>".utf8).write(to: nfo)
        try otherBytes.write(to: otherNfo)
        let store = WorkspaceStore(engineExecutable: { URL(fileURLWithPath: workerPath) }, engineArguments: ["--data-root", root.appendingPathComponent("state").path], defaults: preferences.defaults)
        do {
            await store.start(); #expect(store.ready)
            _ = try await finishRecoveryOperation(try await store.worker.request("workspace.importInputs", params: .object(["paths": .array([.string(video.path), .string(otherVideo.path)])])), worker: store.worker)
            try await store.refresh()
            #expect(store.jobs.count == 2)
            var job = try #require(store.jobs.first { $0.videoPaths.contains { URL(fileURLWithPath: $0).lastPathComponent == video.lastPathComponent } })
            let otherID = try #require(store.jobs.first { $0.videoPaths.contains { URL(fileURLWithPath: $0).lastPathComponent == otherVideo.lastPathComponent } }).jobID
            let edited = try await store.worker.request("jobs.applyEdits", params: .object(["jobId": .string(job.jobID), "expectedReviewRevision": .number(Double(job.reviewRevision)), "edits": .object(["title": .string("Committed recovery fixture")])]))
            let plan = try await store.worker.request("save.preview", params: .object(["jobId": .string(job.jobID), "expectedReviewRevision": edited["reviewRevision"], "options": .object(["overwriteExisting": .bool(true), "includeIdInTitle": .bool(false)])]))
            _ = try await finishRecoveryOperation(try await store.worker.request("save.execute", params: .object(["planId": plan["planId"]])), worker: store.worker)
            try await store.refresh(); job = try #require(store.jobs.first { $0.jobID == job.jobID })
            let committedNfo = try Data(contentsOf: nfo)
            store.edit("title", value: "Manually restored draft after reimport", job: job)
            store.checkedJobIDs = [job.jobID]; store.selectNavigation([job.jobID]); store.showingTransactionRecovery = true
            store.reloadTransactionRecovery(); try await recoveryIdle(store)
            let record = try #require(store.transactionRecoveryRecords.first)
            store.inspectTransactionRecovery(record["recordId"].stringValue); try await recoveryIdle(store)
            #expect(store.transactionRecoveryInspection["canArchive"].boolValue && store.transactionRecoveryInspection["outcome"].stringValue == "committed")
            do { try await store.archiveTransactionRecovery(confirmed: false); Issue.record("Archiving requires explicit confirmation.") } catch { }
            #expect(FileManager.default.fileExists(atPath: record["recordPath"].stringValue))
            store.archiveVerifiedTransactionRecovery(); try await recoveryIdle(store)
            #expect(store.errorMessage == nil && store.transactionRecoveryRecords.isEmpty)
            #expect(store.jobs.first { $0.jobID == job.jobID }?.localNfoSaveBlocked == true)
            #expect(store.jobs.first { $0.jobID == otherID }?.localNfoSaveBlocked == false)
            #expect(store.drafts[job.jobID]?["title"] == "Manually restored draft after reimport")
            #expect(try Data(contentsOf: nfo) == committedNfo && Data(contentsOf: video) == videoBytes && Data(contentsOf: otherNfo) == otherBytes)
            let reference = root.appendingPathComponent("review-reference.json")
            try store.exportReviewReference(to: reference)
            let document = try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: reference))
            let preservedTitle = document["drafts"][job.jobID]["title"].stringValue
            #expect(!preservedTitle.isEmpty && document["verificationToken"] == .null)
            let blockedJob = try #require(store.jobs.first { $0.jobID == job.jobID })
            do {
                _ = try await store.worker.request("save.preview", params: .object(["jobId": .string(job.jobID), "expectedReviewRevision": .number(Double(blockedJob.reviewRevision))]))
                Issue.record("The pre-recovery baseline must not remain saveable.")
            } catch let error as RPCFailure { #expect(error.reason == "SOURCE_CHANGED") }
            _ = try await store.worker.request("jobs.remove", params: .object(["jobId": .string(job.jobID)]))
            _ = try await finishRecoveryOperation(try await store.worker.request("workspace.importInputs", params: .object(["paths": .array([.string(video.path)])])), worker: store.worker)
            try await store.refresh()
            let fresh = try #require(store.jobs.first { $0.videoPaths.contains { URL(fileURLWithPath: $0).lastPathComponent == video.lastPathComponent } })
            #expect(!fresh.localNfoSaveBlocked && fresh.jobID != job.jobID)
            store.showingTransactionRecovery = false; store.writeNfo = true; store.writePoster = false; store.writeFanart = false; store.writeSamples = false
            store.targetMode = "VideoDirectory"; store.renameVideo = false; store.includeIDInTitle = false; store.skipSavePreview = true
            store.checkedJobIDs = [fresh.jobID]; store.edit("title", value: preservedTitle, job: fresh)
            store.saveActionTargets(); try await recoveryIdle(store)
            #expect(store.errorMessage == nil && !store.operationHadProblems)
            let saved = try String(contentsOf: nfo, encoding: .utf8)
            #expect(saved.contains(preservedTitle) && saved.contains("unknown") && saved.contains("Preserve"))
            #expect(try Data(contentsOf: video) == videoBytes && Data(contentsOf: otherNfo) == otherBytes)
            await store.worker.shutdown()
        } catch { await store.worker.shutdown(); throw error }
    }

    private func finishRecoveryOperation(_ started: JSONValue, worker: WorkerClient) async throws -> JSONValue {
        let id = started["operationId"]
        for _ in 0..<1000 {
            let state = try await worker.request("operations.get", params: .object(["operationId": id]))
            if state["status"].stringValue == "completed" { return state["result"] }
            if ["failed", "canceled"].contains(state["status"].stringValue) { throw RPCFailure(code: -1, message: String(describing: state)) }
            try await Task.sleep(for: .milliseconds(5))
        }
        throw RPCFailure(code: -1, message: "Synthetic recovery operation did not settle.")
    }
}

// Opt in for release-build comparisons. No wall-clock threshold on shared CI hosts.
@Suite @MainActor struct QueueMeasurements {
    @Test(.enabled(if: ProcessInfo.processInfo.environment["JAVMETALITE_MEASURE_QUEUE"] == "1"))
    func thousandMovies() {
        _ = NSApplication.shared
        let preferences = TestPreferenceDomain()
        let store = WorkspaceStore(defaults: preferences.defaults)
        store.ready = true
        store.capabilities = .object(["batchSave": .bool(true)])
        let items = (0..<1000).map { n -> JSONValue in
            let id = String(format: "FILM-%04d", n)
            return .object(["jobId": .string(id), "itemId": .string(id), "canImport": .bool(true),
                "movieId": .string(id), "metadata": .object(["id": .string(id), "title": .string("港湾の記録 · Dawn \(n)")]),
                "videoPaths": .array([.string("/tmp/fixture/\(id)-cut.mkv")]),
                "saveState": .string(n.isMultiple(of: 3) ? "Completed" : "Pending"),
                "hasFailedSources": .bool(n.isMultiple(of: 7))])
        }
        store.jobs = items.map(MovieJobSnapshot.init)
        store.selectNavigation(["FILM-0999"])
        var checksum = 0
        func measure(_ name: String, iterations: Int = 31, _ operation: (Int) -> Int) {
            let clock = ContinuousClock()
            var samples = [Double]()
            for i in 0...iterations {
                let start = clock.now
                checksum += operation(i)
                let elapsed = (clock.now - start).components
                if i > 0 { samples.append(Double(elapsed.seconds) * 1000 + Double(elapsed.attoseconds) / 1e15) }
            }
            samples.sort()
            print("QUEUE \(name) ms median=\(samples[samples.count / 2]) p95=\(samples[Int(Double(samples.count) * 0.95)])")
        }
        measure("search") { i in
            store.searchText = ["09", "CUT", "Dawn 85", "未知", "film-001"][i % 5]
            return store.visibleJobs.count
        }
        store.searchText = "CUT"
        measure("filteredRefresh") { _ in
            var count = store.visibleJobs.count + store.unsavedCount
            for category in QueueCategory.allCases { count += store.categoryJobs(category).count }
            return count + store.visibleJobs.count
        }
        store.searchText = ""
        measure("navigation") { i in
            store.selectNavigation([i.isMultiple(of: 2) ? "FILM-0998" : "FILM-0999"])
            return (store.selectedJob?.jobID.count ?? 0) + store.actionTargetCount + (store.canSearchActionTargets ? 1 : 0)
        }
        store.showBatchOverview()
        store.setAllChecks(true)
        measure("batchActions") { _ in
            store.actionTargetCount + (store.canSearchActionTargets ? 1 : 0) + (store.canPreviewActionTargets ? 1 : 0)
        }
        var review = InputDiscoveryReview(InputDiscovery(.object(["items": .array(items)])))
        measure("importSelection") { i in
            review.setSelected("FILM-0999", i.isMultiple(of: 2))
            return review.availableIDs.count + review.recognizedIDs.count + review.selectedIDs.count
        }
        #expect(checksum > 0 && store.actionTargetCount == 1000)
        print("QUEUE checksum=\(checksum)")
    }
}
