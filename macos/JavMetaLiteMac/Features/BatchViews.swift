import SwiftUI
#if SWIFT_PACKAGE
import WorkerKit
#endif

struct BatchSummaryView: View {
    @EnvironmentObject var store: WorkspaceStore
    @FocusState private var listFocused: Bool
    var body: some View {
        VStack(alignment: .leading, spacing: 13) {
            HStack(alignment: .firstTextBaseline) {
                Text(tr("batchMode")).font(.system(size: 24, weight: .bold))
                Text(String(format: tr("checkedMovieCount"), store.checkedJobs.count))
                    .foregroundStyle(.secondary).monospacedDigit()
                Spacer()
                Button(tr(store.allMoviesChecked ? "uncheckAllMovies" : "checkAllMovies")) { store.toggleAllChecks() }
                    .help(tr("checkAllMoviesHelp"))
                Menu {
                    Button(tr("selectRecognizedQueue")) { store.selectRecognized() }
                    Button(tr("selectPendingQueue")) { store.selectCategory(.pending) }
                    Button(tr("selectIssuesQueue")) { store.selectCategory(.issues) }
                    Button(tr("clearChecks")) { store.setAllChecks(false) }
                    Divider()
                    Button(tr("confirmParts")) { store.reviewParts() }.disabled(!store.canReviewParts)
                } label: { Image(systemName: "ellipsis.circle").font(.title3) }
                    .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().accessibilityLabel(tr("queueActions"))
            }
            if store.isFiltering { filterSummary }
            if store.visibleJobs.isEmpty {
                ContentUnavailableView {
                    Label(tr("noMovieMatches"), systemImage: "magnifyingglass")
                } actions: {
                    Button(tr("resetFilter")) { store.searchText = ""; store.queueCategory = .all }
                }.frame(maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(store.visibleJobs) { job in
                            HStack(spacing: 14) {
                                Toggle(isOn: Binding(get: { store.checkedJobIDs.contains(job.jobID) },
                                    set: { store.setChecked(job.jobID, checked: $0) })) {
                                    QueueRow(job: job)
                                }.toggleStyle(.checkbox).accessibilityLabel(tr("includeInBatch") + " · " + store.value("id", job: job))
                                Spacer(minLength: 8)
                                if let path = job.videoPaths.first {
                                    Text(URL(fileURLWithPath: path, isDirectory: false).lastPathComponent)
                                        .font(.callout).lineLimit(1).truncationMode(.middle)
                                        .foregroundStyle(.secondary).help(path).frame(maxWidth: 280, alignment: .trailing)
                                }
                                Button { store.selectNavigation([job.jobID]) } label: {
                                    Image(systemName: "arrow.up.right").frame(width: 23, height: 23)
                                }.buttonStyle(.borderless).accessibilityLabel(tr("viewCurrentMovie")).help(tr("viewCurrentMovie"))
                            }.padding(.horizontal, 14).padding(.vertical, 4)
                            Divider().padding(.leading, 14)
                        }
                    }
                }
                .focusable().focused($listFocused)
                .simultaneousGesture(TapGesture().onEnded { listFocused = true })
                .accessibilityLabel(tr("batchMode"))
                .background(FilmDesk.surface, in: RoundedRectangle(cornerRadius: 10))
                .overlay { RoundedRectangle(cornerRadius: 10).strokeBorder(FilmDesk.line).allowsHitTesting(false) }
                .onKeyPress(keys: ["a", "A"], phases: .down) { press in
                    guard press.modifiers.contains(.command) else { return .ignored }
                    store.setAllChecks(!press.modifiers.contains(.shift)); return .handled
                }
            }
            if store.sourceMode != "libredmm" { Text(tr("r18BatchSlowNote")).font(.caption).foregroundStyle(.secondary) }
            HStack(spacing: 10) {
                QuerySourcePicker(compact: true)
                if store.sourceMode == "custom" {
                    Button { store.showingSourceProfile = true } label: { Image(systemName: "slider.horizontal.3") }
                        .help(tr("configureSources")).accessibilityLabel(tr("configureSources"))
                }
                Button(store.queryActionLabel) { store.searchActionTargets() }.disabled(!store.canSearchActionTargets)
                Spacer(minLength: 0)
                Button { store.saveActionTargets() } label: {
                    Label(store.saveActionLabel, systemImage: store.skipSavePreview ? "square.and.arrow.down" : "doc.text.magnifyingglass")
                }.buttonStyle(DeskPrimaryButton()).disabled(!store.canPreviewActionTargets)
            }
        }.disabled(store.working || store.statusUnconfirmed)
    }

    private var filterSummary: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                Text(String(format: tr("filterResults"), store.visibleJobs.count, store.jobs.count))
                    .foregroundStyle(.secondary)
                if store.hiddenCheckedCount > 0 {
                    Label(String(format: tr("hiddenChecks"), store.hiddenCheckedCount), systemImage: "eye.slash.fill")
                        .foregroundStyle(FilmDesk.amber).fontWeight(.medium)
                    Text(tr("scopeWarning")).foregroundStyle(.secondary).font(.caption)
                }
            }.font(.callout.monospacedDigit())
            Spacer()
            Button(tr("resetFilter")) { store.searchText = ""; store.queueCategory = .all }
            Button(tr("visibleOnly")) { store.checkVisibleOnly() }.disabled(store.visibleJobs.isEmpty)
        }.padding(12).background(FilmDesk.inset, in: RoundedRectangle(cornerRadius: 9))
    }
}

struct BatchResultView: View {
    @EnvironmentObject var store: WorkspaceStore
    @Environment(\.dismiss) private var dismiss
    @ViewState private var listHeight: CGFloat = 128

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text(tr("operationResults")).font(.system(size: 22, weight: .bold)).accessibilityAddTraits(.isHeader)
                Spacer()
                Image(systemName: "list.bullet.clipboard").font(.title2).foregroundStyle(FilmDesk.accent)
                    .accessibilityHidden(true)
            }
            ScrollViewReader { reader in
                ScrollView {
                    rows(reader)
                        .onGeometryChange(for: CGFloat.self) { min(380, max(64, ceil($0.size.height))) } action: { listHeight = $0 }
                }.frame(height: listHeight).scrollBounceBehavior(.basedOnSize)
            }
            HStack { Spacer(); Button(tr("close")) { dismiss() }.keyboardShortcut(.cancelAction) }
        }.padding(22).frame(width: 740).background(FilmDesk.paper).tint(FilmDesk.accent)
    }

    private func rows(_ reader: ScrollViewProxy) -> some View {
        let results = store.operationResults
        let issues = store.operationCleanupIssues
        let warnings = batchWarnings
        return LazyVStack(alignment: .leading, spacing: 8) {
            ForEach(results.indices, id: \.self) { index in
                let result = MovieResult(results[index])
                MovieResultRow(result: result, job: store.jobWithID(result.jobID)) {
                    reader.scrollTo(result.jobID, anchor: .top)
                }.id(result.jobID)
            }
            ForEach(warnings.indices, id: \.self) { index in
                Label(warnings[index], systemImage: "exclamationmark.triangle")
                    .font(.callout).foregroundStyle(FilmDesk.amber).textSelection(.enabled)
            }
            ForEach(issues.indices, id: \.self) { index in
                let issue = issues[index]
                VStack(alignment: .leading, spacing: 6) {
                    Label(tr("outcome.cleanupRequired"), systemImage: "exclamationmark.triangle").font(.callout)
                    Text(issue["path"].stringValue).font(.caption).textSelection(.enabled)
                    Text(issue["message"].stringValue).font(.caption).textSelection(.enabled)
                }
            }
            if results.isEmpty && issues.isEmpty && warnings.isEmpty, let message = store.resultMessage {
                Text(message).foregroundStyle(.secondary).textSelection(.enabled)
            }
        }.padding(3)
    }

    // The Worker also returns per-source failures in the batch summary.
    // Keep only unassigned diagnostics outside the movie disclosures.
    private var batchWarnings: [String] {
        guard !store.operationWarnings.isEmpty else { return [] }
        var shown = Set(store.operationCleanupIssues.map { $0["path"].stringValue })
        for row in store.operationResults {
            let result = MovieResult(row)
            shown.formUnion(result.warnings)
            if !result.error.isEmpty, let job = store.jobWithID(result.jobID) {
                shown.insert(job.metadata["id"].stringValue + ": " + result.error)
            }
        }
        return store.operationWarnings.filter { !shown.contains($0) }
    }
}

struct MovieResult {
    let jobID: String
    let status: String
    let outputs: [JSONValue]
    let attempts: [JSONValue]
    let warnings: [String]
    let error: String
    var hasDetails: Bool { !outputs.isEmpty || !attempts.isEmpty || !warnings.isEmpty || !error.isEmpty }

    init(_ row: JSONValue) {
        jobID = row["jobId"].stringValue
        outputs = row["outputs"].arrayValue
        attempts = row["attempts"].arrayValue
        warnings = row["warnings"].arrayValue.map(\.stringValue)
        error = row["error"]["message"].stringValue
        status = row["outcome"].stringValue == "partialFailure" ? "partial" : row["status"].stringValue.lowercased()
    }

    // Keep the original path for Finder. Show a shared folder once for a run
    // of files, including a new heading when the stills subfolder starts.
    func file(at index: Int) -> (folder: String?, name: String, path: String) {
        let path = outputs[index].stringValue
        guard let slash = path.lastIndex(of: "/"), path.index(after: slash) < path.endIndex else { return (nil, path, path) }
        let folder = path[...slash]
        let previous = index > 0 ? outputs[index - 1].stringValue : ""
        let sameFolder = previous.lastIndex(of: "/").map { previous[...$0].utf8.elementsEqual(folder.utf8) } ?? false
        return (sameFolder ? nil : String(folder), String(path[path.index(after: slash)...]), path)
    }
}

private struct MovieResultRow: View {
    @EnvironmentObject var store: WorkspaceStore
    let result: MovieResult
    let job: MovieJobSnapshot?
    let revealDetails: () -> Void
    @ViewState private var expanded = false
    @ViewState private var hovered = false

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            if result.hasDetails {
                Button { expanded.toggle() } label: { summary }
                    .buttonStyle(.plain).accessibilityValue(tr(expanded ? "expanded" : "collapsed"))
                    .background(hovered ? FilmDesk.accent.opacity(0.06) : .clear, in: RoundedRectangle(cornerRadius: 10))
                    .onHover { hovered = $0 }
                    .onChange(of: expanded) { _, isOpen in if isOpen { revealDetails() } }
            } else {
                summary
            }
            if expanded {
                Divider()
                details
            }
        }
        .background(FilmDesk.surface, in: RoundedRectangle(cornerRadius: 10))
        .overlay { RoundedRectangle(cornerRadius: 10).strokeBorder(FilmDesk.line).allowsHitTesting(false) }
    }

    private var summary: some View {
        let id = job?.metadata["id"].stringValue ?? ""
        let title = job.map { store.displayTitle(for: $0) } ?? store.jobLabel(result.jobID)
        return HStack(spacing: 10) {
            Image(systemName: expanded ? "chevron.down" : "chevron.right")
                .font(.caption.weight(.bold)).frame(width: 12).foregroundStyle(.secondary)
                .opacity(result.hasDetails ? 1 : 0).accessibilityHidden(true)
            if !id.isEmpty {
                Text(id).font(.system(.callout, design: .monospaced).weight(.semibold)).lineLimit(1)
                    .foregroundStyle(FilmDesk.accent).padding(.horizontal, 7).padding(.vertical, 4)
                    .background(FilmDesk.accent.opacity(0.10), in: RoundedRectangle(cornerRadius: 5))
                    .layoutPriority(1)
            }
            if id != title {
                Text(title).font(.headline).lineLimit(expanded ? nil : 1)
                    .multilineTextAlignment(.leading).help(title)
            }
            Spacer(minLength: 0)
            if !result.outputs.isEmpty {
                Text(String(format: tr("resultFileCount"), result.outputs.count))
                    .font(.callout.monospacedDigit()).foregroundStyle(.secondary).fixedSize()
            }
            status.fixedSize()
        }
        .padding(.horizontal, 14).padding(.vertical, 14)
        .frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
    }

    private var status: some View {
        let icon: String
        let color: Color
        switch result.status {
        case "completed": (icon, color) = ("checkmark.circle.fill", .green)
        case "failed": (icon, color) = ("xmark.circle.fill", .red)
        case "partial": (icon, color) = ("exclamationmark.triangle.fill", FilmDesk.amber)
        case "canceled": (icon, color) = ("minus.circle", .secondary)
        default: (icon, color) = ("circle.dotted", .secondary)
        }
        return Label { Text(tr("result." + result.status)) } icon: { Image(systemName: icon).foregroundStyle(color) }
            .font(.callout.weight(.medium))
    }

    private var details: some View {
        VStack(alignment: .leading, spacing: 8) {
            if !result.error.isEmpty {
                Text(result.error).foregroundStyle(FilmDesk.amber).textSelection(.enabled)
            }
            ForEach(result.attempts.indices, id: \.self) { index in
                let attempt = result.attempts[index]
                let name = attempt["displayName"].stringValue
                Label(name.isEmpty ? sourceName(attempt["source"].stringValue) : name,
                      systemImage: attempt["success"].boolValue ? "checkmark.circle" : "xmark.circle")
                    .foregroundStyle(attempt["success"].boolValue ? FilmDesk.accent : FilmDesk.amber)
            }
            ForEach(result.warnings.indices, id: \.self) { index in
                Text(result.warnings[index]).foregroundStyle(FilmDesk.amber).textSelection(.enabled)
            }
            ForEach(result.outputs.indices, id: \.self) { index in
                let file = result.file(at: index)
                if let folder = file.folder {
                    Label(folder, systemImage: "folder").font(.caption).foregroundStyle(.secondary)
                        .textSelection(.enabled).padding(.top, index == 0 ? 0 : 6)
                }
                Button { store.reveal(file.path) } label: {
                    Label(file.name, systemImage: "doc").multilineTextAlignment(.leading)
                }.buttonStyle(.link).padding(.leading, 18)
                    .accessibilityLabel(file.path).accessibilityHint(tr("showFinder")).help(file.path)
            }
        }.font(.callout).fixedSize(horizontal: false, vertical: true)
            .padding(.leading, 36).padding(.trailing, 16).padding(.vertical, 14)
    }
}

struct MultipartReviewView: View {
    @EnvironmentObject var store: WorkspaceStore
    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            Label(tr("confirmParts"), systemImage: "film.stack").font(.title2.weight(.semibold))
            Text(tr("partsConfirmExplanation")).font(.callout)
            if let firstID = store.partsReviewIDs.first, let first = store.jobWithID(firstID) {
                Text(String(format: tr("partsMetadataSource"), store.value("id", job: first) + " · " + store.value("title", job: first))).font(.callout).foregroundStyle(.secondary)
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    ForEach(Array(store.partsReviewIDs.enumerated()), id: \.element) { index, jobID in
                        if let job = store.jobWithID(jobID) {
                            HStack(alignment: .top, spacing: 12) {
                                Text("CD\(index + 1)").font(.headline).frame(width: 48, alignment: .leading)
                                VStack(alignment: .leading, spacing: 4) {
                                    Text(job.metadata["id"].stringValue).font(.headline)
                                    ForEach(job.videoPaths, id: \.self) { Text($0).font(.caption).textSelection(.enabled) }
                                }
                                Spacer()
                                Button { store.movePart(jobID, by: -1) } label: { Image(systemName: "arrow.up") }.disabled(index == 0).accessibilityLabel(tr("movePartUp"))
                                Button { store.movePart(jobID, by: 1) } label: { Image(systemName: "arrow.down") }.disabled(index == store.partsReviewIDs.count - 1).accessibilityLabel(tr("movePartDown"))
                            }
                            Divider()
                        }
                    }
                }
            }
            Text(tr("partsNoWriteYet")).font(.caption).foregroundStyle(.secondary)
            HStack { Button(tr("cancel")) { store.showingParts = false }.keyboardShortcut(.cancelAction); Spacer(); Button(tr("previewCombinedParts")) { store.confirmPartsPreview() }.buttonStyle(.borderedProminent).disabled(store.partsReviewIDs.count < 2) }
        }.padding(24).frame(width: 760, height: 500)
    }
}
