import SwiftUI
#if SWIFT_PACKAGE
import WorkerKit
#endif

struct SaveReviewView: View {
    @EnvironmentObject var store: WorkspaceStore
    let preview: SavePreview

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text(tr("reviewSaveTitle")).font(.system(size: 22, weight: .bold)).accessibilityAddTraits(.isHeader)
                if preview.combinesParts {
                    Text(String(format: tr("reviewCombinedPartsCount"), preview.jobIDs.count))
                        .font(.callout).foregroundStyle(.secondary)
                } else if preview.jobs.count > 1 {
                    Text(String(format: tr("movieCount"), preview.jobs.count))
                        .font(.callout.monospacedDigit()).foregroundStyle(.secondary)
                }
                Spacer()
                Image(systemName: "doc.text.magnifyingglass").font(.title2).foregroundStyle(FilmDesk.accent)
                    .accessibilityHidden(true)
            }
            if preview.jobs.count > 1 {
                let summary = preview.summary
                HStack(spacing: 18) {
                    Label(String(format: tr("previewChangeCount"), summary.edits), systemImage: "list.bullet")
                    if summary.updates > 0 {
                        Label(String(format: tr("previewReplacements"), summary.updates), systemImage: "arrow.triangle.2.circlepath")
                            .foregroundStyle(FilmDesk.amber)
                    }
                    if summary.removals > 0 {
                        Label(String(format: tr("previewRemovals"), summary.removals), systemImage: "minus.circle")
                            .foregroundStyle(.red)
                    }
                }.font(.callout.monospacedDigit().weight(.medium))
            }
            if !preview.canExecute || store.previewStale {
                Label(tr(store.previewStale ? "previewStale" : "saveBlockedSummary"), systemImage: "exclamationmark.octagon.fill")
                    .font(.callout.weight(.medium)).foregroundStyle(FilmDesk.amber)
            }
            MovieDisclosureList(maxHeight: 332) { reader in
                ForEach(preview.jobs) { group in
                    MovieDisclosureRow(jobID: group.jobID, heading: store.reviewedHeading(group.jobID), reader: reader) {
                        movieSummary(group)
                    } details: {
                        movieDetails(group)
                    }
                }
                ForEach(displayWarnings(preview.warnings, excluding: Set(preview.jobs.flatMap { $0.warnings }.map(warningLabel))), id: \.self) {
                    Label($0, systemImage: "exclamationmark.triangle").font(.callout).foregroundStyle(FilmDesk.amber)
                }
                let listed = Set(preview.jobs.flatMap(\.blockingConflicts))
                ForEach(preview.blockingConflicts.filter { !listed.contains($0) }, id: \.self) { conflictRow($0) }
            }.id(preview.planID)
            Divider()
            Text(tr("reviewSaveConsent")).font(.callout).fixedSize(horizontal: false, vertical: true)
            HStack {
                Text(tr(preview.containsVideoTransfer ? "verifiedCopyNote" : "videoUnchanged")).font(.caption).foregroundStyle(.secondary).frame(maxWidth: 390, alignment: .leading)
                Spacer()
                Button(tr("cancel")) { store.preview = nil }.keyboardShortcut(.cancelAction)
                Button(tr("confirmSave")) { store.save() }.buttonStyle(DeskPrimaryButton()).keyboardShortcut(.defaultAction)
                    .disabled(!preview.canExecute || store.previewStale || store.working)
            }
        }.padding(22).frame(width: 760).background(FilmDesk.paper).tint(FilmDesk.accent)
    }

    private func movieSummary(_ group: SavePreviewJob) -> some View {
        HStack(spacing: 10) {
            if group.summary.hasConflict {
                Label(tr("previewConflict"), systemImage: "xmark.octagon.fill").foregroundStyle(.red)
            } else if let warning = group.additionalWarnings.first {
                Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(FilmDesk.amber)
                    .accessibilityLabel(warningLabel(warning)).help(warningLabel(warning))
            }
            if preview.jobs.count == 1 && group.summary.updates > 0 {
                Text(String(format: tr("previewReplacements"), group.summary.updates)).foregroundStyle(FilmDesk.amber)
            }
            if group.summary.removals > 0 {
                Text(String(format: tr("previewRemovals"), group.summary.removals)).foregroundStyle(.red)
            }
            if preview.jobs.count > 1 || group.summary.edits == 0 || group.summary.edits > group.summary.updates + group.summary.removals {
                Text(String(format: tr("previewEdits"), group.summary.edits)).foregroundStyle(.secondary)
            }
        }.font(.callout.monospacedDigit().weight(.medium)).fixedSize()
    }

    private func movieDetails(_ group: SavePreviewJob) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            ForEach(group.blockingConflicts, id: \.self) { conflictRow($0) }
            ForEach(displayWarnings(group.additionalWarnings), id: \.self) {
                Label($0, systemImage: "exclamationmark.triangle").font(.callout).foregroundStyle(FilmDesk.amber)
                    .textSelection(.enabled)
            }
            if let job = store.jobWithID(group.jobID), hasUnloadedSelection(job) {
                Text(tr("saveWithoutLoadedPreviews")).font(.caption).foregroundStyle(.secondary)
            }
            if let title = group.nfoTitle {
                HStack(alignment: .firstTextBaseline, spacing: 10) {
                    Text(tr("plannedNfoTitle")).foregroundStyle(.secondary).fixedSize()
                    if title.isEmpty {
                        Text(tr("emptyNfoTitle")).foregroundStyle(.secondary)
                    } else {
                        Text(title).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                    }
                }.font(.callout)
            }
            if let bytes = group.verifiedCopyBytes {
                Label(String(format: tr("verifiedBytes"), ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)),
                      systemImage: "externaldrive.badge.checkmark").foregroundStyle(FilmDesk.accent).font(.callout)
            }
            let edits = group.changes.filter { !SavePreview.Summary.isUnchanged($0) || $0["conflict"].boolValue }
            let kept = group.changes.filter { SavePreview.Summary.isUnchanged($0) && !$0["conflict"].boolValue }
            changeRows(edits)
            if !kept.isEmpty {
                Divider()
                DisclosureGroup(String(format: tr("previewKept"), kept.count)) {
                    changeRows(kept)
                }.font(.callout)
            }
        }.padding(.leading, 36).padding(.trailing, 16).padding(.vertical, 14)
    }

    private func changeRows(_ changes: [JSONValue]) -> some View {
        ForEach(changes.indices, id: \.self) { index in
            if index > 0 { Divider() }
            changeRow(changes[index])
        }
    }

    private func hasUnloadedSelection(_ job: MovieJobSnapshot) -> Bool {
        job.artwork.contains { art in
            guard art["selected"].boolValue, store.artworkPaths[store.artworkKey(art, jobID: job.jobID)] == nil else { return false }
            switch art["kind"].stringValue {
            case "poster": return store.writePoster
            case "fanart": return store.writeFanart || store.writePoster && art["source"].stringValue != "local"
            case "sample": return store.writeSamples
            default: return false
            }
        }
    }
    private func changeRow(_ change: JSONValue) -> some View {
        let operation = change["operation"].stringValue
        let color: Color = if change["conflict"].boolValue || operation == "RemoveFile" { .red }
            else if SavePreview.Summary.isUpdate(change) { FilmDesk.amber }
            else if operation == "KeepFile" && !SavePreview.Summary.isPreservedMove(change) { .secondary }
            else { FilmDesk.accent }
        return HStack(alignment: .top, spacing: 14) {
            Text(operationLabel(change)).font(.callout.weight(.semibold)).foregroundStyle(color)
                .padding(.horizontal, 8).padding(.vertical, 3)
                .background(color.opacity(0.095), in: RoundedRectangle(cornerRadius: 5))
                .frame(width: 114, alignment: .leading)
            VStack(alignment: .leading, spacing: 5) {
                let target = change["target"].stringValue
                let source = change["source"].stringValue
                let file = URL(fileURLWithPath: target, isDirectory: false)
                let isStill = file.deletingLastPathComponent().lastPathComponent.lowercased() == "extrafanart"
                    && ["jpg", "jpeg", "png", "webp"].contains(file.pathExtension.lowercased())
                Text(isStill ? tr("artwork.sample") + " · " + file.lastPathComponent : file.lastPathComponent)
                    .font(.body.weight(.medium))
                if !source.isEmpty && source != target {
                    Text(source).foregroundStyle(.secondary).textSelection(.enabled)
                    Label(target, systemImage: "arrow.down.right").textSelection(.enabled)
                } else { Text(target).foregroundStyle(.secondary).textSelection(.enabled) }
                let reason = changeReason(change)
                if !reason.isEmpty {
                    DisclosureGroup(tr("technicalDetails")) {
                        Text(reason).textSelection(.enabled)
                        let raw = change["reason"].stringValue
                        if !raw.isEmpty && raw != reason { Text(raw).textSelection(.enabled) }
                    }.font(.caption).foregroundStyle(.secondary)
                }
            }.font(.callout).frame(maxWidth: .infinity, alignment: .leading)
        }
    }
    private func conflictRow(_ message: String) -> some View {
        HStack(alignment: .top) {
            Image(systemName: "xmark.octagon.fill").foregroundStyle(.red)
            Text(SaveReviewText.conflict(message)).foregroundStyle(.primary).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
        }.font(.callout).padding(10).background(Color(nsColor: .controlBackgroundColor), in: RoundedRectangle(cornerRadius: 6))
    }
    func changeReason(_ change: JSONValue) -> String {
        if change["operation"].stringValue == "KeepFile" { return tr(SavePreview.Summary.isPreservedMove(change) ? "preservedMoveReason" : "keepFileReason") }
        if change["operation"].stringValue == "CopyAndVerifyVideo" { return tr("verifiedCopyNote") }
        if change["operation"].stringValue == "RemoveFile" { return tr("removePlannedFileReason") }
        let ext = URL(fileURLWithPath: change["target"].stringValue).pathExtension.lowercased()
        if ext == "nfo" { return tr("nfoChangeReason") }
        if ["jpg", "jpeg", "png", "webp"].contains(ext) { return tr("artworkChangeReason") }
        return change["reason"].stringValue
    }
    func operationLabel(_ change: JSONValue) -> String {
        if SavePreview.Summary.isPreservedMove(change) {
            return tr(change["requiresOverwrite"].boolValue ? "operation.overwritefile" : "operation.preservedMove")
        }
        let operation = change["operation"].stringValue
        let key = "operation." + operation.lowercased()
        let translated = tr(key)
        return translated == key ? operation : translated
    }
    private func warningLabel(_ warning: String) -> String {
        switch warning {
        case "Videos will be copied with full SHA-256 verification, committed, then originals retired. Real device-loss scenarios require separate validation.":
            return tr("verifiedCopyNote")
        case "NFO output is disabled; edited metadata will not be written.":
            return tr("warning.nfoDisabled")
        case "Unique secondary sidecars remain at their original paths; only the first movie's reviewed metadata is used.":
            return tr("warning.partsSidecarsPreserved")
        default: return warning
        }
    }
    private func displayWarnings(_ warnings: [String], excluding: Set<String> = []) -> [String] {
        var seen = excluding
        return warnings.map(warningLabel).filter { seen.insert($0).inserted }
    }
}

enum SaveReviewText {
    static func conflict(_ message: String, localize: (String) -> String = tr) -> String {
        let prefix = "Cross-job input/output conflict: "
        if message.hasPrefix(prefix) {
            // Only translate the known explanation; preserve the actual path,
            // including percent signs, whitespace and Unicode, byte for byte.
            return String(format: localize("conflict.crossJob"), String(message.dropFirst(prefix.count)))
        }
        if message == "Existing sidecar replacement requires explicit confirmation." {
            return localize("conflict.sidecarConsent")
        }
        return message
    }
}

struct SettingsView: View {
    @EnvironmentObject var store: WorkspaceStore
    @Environment(\.colorScheme) private var colorScheme

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 17) {
                group("appearanceAndLanguage", icon: "circle.lefthalf.filled") {
                    HStack {
                        Text(tr("appearance")).accessibilityHidden(true)
                        Spacer()
                        Picker(tr("appearance"), selection: Binding(get: { store.appearance }, set: store.changeAppearance)) {
                            Text(tr("followSystem")).tag("system")
                            Text(tr("lightAppearance")).tag("light")
                            Text(tr("darkAppearance")).tag("dark")
                        }.labelsHidden().pickerStyle(.segmented).fixedSize()
                    }
                    Divider()
                    HStack {
                        Text(tr("interfaceLanguage")).accessibilityHidden(true)
                        Spacer()
                        Picker(tr("interfaceLanguage"), selection: Binding(get: { store.language }, set: store.changeLanguage)) {
                            ForEach(AppLanguage.allCases) { Text($0.nativeName).tag($0.rawValue) }
                        }.labelsHidden().fixedSize().id(colorScheme)
                    }
                    note("languageNote")
                }
                group("saveDefaults", icon: "square.and.arrow.down") {
                    Toggle(isOn: $store.includeIDInTitle) { HStack { Text(tr("includeIDTitle")); Spacer() } }
                    Divider()
                    Toggle(isOn: $store.skipSavePreview) { HStack { Text(tr("skipSavePreview")); Spacer() } }
                        .help(tr("skipSavePreviewHelp"))
                    note(store.skipSavePreview ? "saveSafeguards" : "previewEnabledNote")
                }
                group("privacy", icon: "hand.raised") {
                    Text(tr("privacyMessage")).font(.callout).fixedSize(horizontal: false, vertical: true)
                    note(store.supportsArtwork ? "fullOutputNote" : "nfoOnlyNote")
                    Divider()
                    HStack(spacing: 12) {
                        if let path = store.dataRoot {
                            Text(path).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                                .truncationMode(.middle).textSelection(.enabled).help(path)
                        }
                        Spacer(minLength: 0)
                        Button { store.openLogs() } label: { Label(tr("openLogs"), systemImage: "folder") }
                            .disabled(store.logRoot == nil).fixedSize()
                    }
                }
                note("preferencesSavedAutomatically").frame(maxWidth: .infinity)
            }.padding(20)
        }.background(FilmDesk.paper).tint(FilmDesk.accent).toggleStyle(.switch)
    }

    private func note(_ key: String) -> some View {
        Text(tr(key)).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
    }

    private func group<Content: View>(_ key: String, icon: String, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 7) {
            Label { Text(tr(key)) } icon: { Image(systemName: icon).foregroundStyle(FilmDesk.accent) }
                .font(.headline).accessibilityAddTraits(.isHeader)
            VStack(alignment: .leading, spacing: 8, content: content)
                .frame(maxWidth: .infinity, alignment: .leading).padding(12)
                .background(FilmDesk.surface, in: RoundedRectangle(cornerRadius: 10))
                .overlay { RoundedRectangle(cornerRadius: 10).strokeBorder(FilmDesk.line) }
        }
    }
}
