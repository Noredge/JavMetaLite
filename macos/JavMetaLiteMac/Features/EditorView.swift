import SwiftUI
#if SWIFT_PACKAGE
import WorkerKit
#endif

struct EditorView: View {
    @EnvironmentObject var store: WorkspaceStore
    let job: MovieJobSnapshot
    @ViewState private var kind = "poster"
    @ViewState private var editing = false
    @ViewState private var focusField: String?
    private enum GallerySection: String, Identifiable {
        case poster, fanart, sample
        var id: String { rawValue }
    }
    @ViewState private var gallery: GallerySection?
    private func value(_ field: String) -> String { store.value(field, job: job) }
    private var title: String { store.displayTitle(for: job) }
    private var displayedArt: JSONValue? { ArtworkReviewPolicy.primary(job.artwork, kind: kind) }

    var body: some View {
        GeometryReader { geometry in
            let narrow = geometry.size.width < 600
            let margin: CGFloat = narrow ? 16 : 26
            VStack(spacing: 0) {
                commands(compact: geometry.size.width < 565)
                    .padding(.horizontal, margin).frame(height: 56)
                Divider()
                ScrollViewReader { reader in
                    ScrollView {
                        VStack(alignment: .leading, spacing: 22) {
                            if editing {
                                editForm
                            } else {
                                let width = min(252, max(135, geometry.size.width * (narrow ? 0.34 : 0.325)))
                                HStack(alignment: .top, spacing: narrow ? 17 : 28) {
                                    cover(width: width)
                                    VStack(alignment: .leading, spacing: narrow ? 12 : 16) {
                                        heading(narrow: narrow)
                                        if !narrow { details }
                                    }.frame(maxWidth: .infinity, alignment: .leading)
                                }
                                if narrow { details }
                            }
                            notes
                            if !editing { localStills }
                        }
                        .padding(.horizontal, margin).padding(.vertical, narrow ? 18 : 26)
                        .frame(maxWidth: 1060, alignment: .leading)
                        .frame(maxWidth: .infinity)
                    }
                    .onChange(of: editing) { _, isEditing in
                        if isEditing { reader.scrollTo(focusField ?? "id", anchor: .center) }
                    }
                }
                Divider()
                fileBar.padding(.horizontal, margin).padding(.vertical, 13).background(FilmDesk.surface)
            }.background(FilmDesk.paper)
        }
        .onAppear {
            if displayedArt == nil && ArtworkReviewPolicy.primary(job.artwork, kind: "fanart") != nil { kind = "fanart" }
        }
        .sheet(item: $gallery) { section in GalleryPicker(job: job, initialKind: section.rawValue) }
    }

    private func commands(compact: Bool) -> some View {
        HStack(spacing: 10) {
            QuerySourcePicker(compact: true).disabled(!store.canAct)
            Button { store.searchActionTargets() } label: {
                Label(tr("searchMetadata"), systemImage: "magnifyingglass")
            }.fixedSize().disabled(!store.canSearchActionTargets)
            Spacer(minLength: 0)
            Button {
                if editing { store.perform { try await store.flush(job.jobID); editing = false } }
                else { beginEditing() }
            } label: {
                let caption = tr(editing ? "doneReview" : "editDetails")
                let symbol = editing ? "checkmark" : "square.and.pencil"
                if compact && !editing { Image(systemName: symbol).accessibilityLabel(caption) }
                else { Label(caption, systemImage: symbol) }
            }.fixedSize().disabled(!store.canAct).help(tr(editing ? "doneReview" : "editDetails"))
            Menu {
                Button(tr("manualBrowserShort")) { store.openBrowser() }.disabled(!store.canOpenBrowser)
                Button(tr("configureSources")) { store.showingSourceProfile = true }
                    .disabled(!store.capabilities["searchR18Dev"].boolValue)
            } label: { Image(systemName: "ellipsis.circle").font(.title3) }
                .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                .accessibilityLabel(tr("queryOptions")).help(tr("queryOptions")).disabled(!store.canAct)
        }
    }

    private func cover(width: CGFloat) -> some View {
        VStack(spacing: 13) {
            let art = displayedArt
            let height = kind == "poster" ? width * 1.43 : width * 0.68
            Button { gallery = GallerySection(rawValue: kind) } label: {
                DeskArtwork(job: job, art: art, height: height, crop: kind == "poster")
                    .overlay {
                        RoundedRectangle(cornerRadius: 9).strokeBorder(FilmDesk.line)
                    }
                    .shadow(color: .black.opacity(art == nil ? 0 : 0.15), radius: 9, y: 5)
            }.buttonStyle(.plain).accessibilityLabel(tr("chooseImages")).disabled(job.artwork.isEmpty || !store.canAct)
            .contextMenu {
                if let art { Button(tr("viewArtwork")) { store.openArtwork(art, job: job) } }
            }
            if !job.artwork.isEmpty {
                Picker(tr("artwork"), selection: $kind) {
                    Text(tr("artwork.poster")).tag("poster")
                    Text(tr("artwork.fanart")).tag("fanart")
                }.labelsHidden().pickerStyle(.segmented).controlSize(width < 170 ? .small : .regular)
                HStack(spacing: 9) {
                    Button { gallery = GallerySection(rawValue: kind) } label: {
                        if width < 175 { Text(tr("chooseImages")) }
                        else { Label(tr("chooseImages"), systemImage: "photo.on.rectangle.angled") }
                    }.buttonStyle(.plain).foregroundStyle(FilmDesk.accent)
                    if let art {
                        Divider().frame(height: 12)
                        Button { store.openArtwork(art, job: job) } label: {
                            Image(systemName: "arrow.up.left.and.arrow.down.right")
                        }.buttonStyle(.plain).help(tr("viewArtwork")).accessibilityLabel(tr("viewArtwork"))
                    }
                }.font(.callout.weight(.medium)).disabled(!store.canAct)
            }
        }.frame(width: width)
    }

    @ViewBuilder private func heading(narrow: Bool) -> some View {
        ViewThatFits(in: .horizontal) {
            HStack {
                identifier
                Spacer(minLength: 8)
                if !job.reviewSources.isEmpty { cachedResults }
            }
            VStack(alignment: .leading, spacing: 9) {
                identifier
                if !job.reviewSources.isEmpty { cachedResults }
            }
        }
        VStack(alignment: .leading, spacing: 6) {
            editableText("title", value("title").isEmpty && title == value("id") ? tr("untitledMovie") : title).font(.system(size: narrow ? 23 : 30, weight: .bold))
                .accessibilityAddTraits(.isHeader)
            if !value("originalTitle").isEmpty && value("originalTitle") != title {
                editableText("originalTitle", value("originalTitle"))
                    .font(.system(.title3, design: .serif).italic()).foregroundStyle(.secondary)
            }
        }
        if !value("releaseDate").isEmpty || !value("runtimeMinutes").isEmpty || !value("rating").isEmpty {
            ViewThatFits(in: .horizontal) {
                HStack(spacing: 15) { facts }.fixedSize()
                VStack(alignment: .leading, spacing: 7) { facts }
            }.font(.callout.weight(.medium)).foregroundStyle(.secondary)
        }
    }
    private var identifier: some View {
        editableText("id", value("id").isEmpty ? tr("unknownID") : value("id"))
            .font(.system(.callout, design: .monospaced).weight(.semibold))
            .foregroundStyle(FilmDesk.accent).padding(.horizontal, 8).padding(.vertical, 4)
            .background(FilmDesk.accent.opacity(0.10), in: RoundedRectangle(cornerRadius: 6))
    }

    @ViewBuilder private var facts: some View {
        if !value("rating").isEmpty {
            HStack(spacing: 4) {
                Image(systemName: "star.fill").foregroundStyle(FilmDesk.amber)
                editableText("rating", value("rating")).foregroundStyle(.primary).fontWeight(.semibold)
            }
        }
        if !value("releaseDate").isEmpty {
            HStack(spacing: 5) {
                Image(systemName: "calendar")
                editableText("releaseDate", value("releaseDate"))
            }
        }
        if !value("runtimeMinutes").isEmpty {
            HStack(spacing: 5) {
                Image(systemName: "clock")
                editableText("runtimeMinutes", String(format: tr("durationMinutes"), value("runtimeMinutes")))
            }
        }
    }

    @ViewBuilder private var details: some View {
        Divider()
        if !value("plot").isEmpty {
            VStack(alignment: .leading, spacing: 7) {
                Text(tr("field.plot")).font(.callout.weight(.semibold)).foregroundStyle(.secondary)
                editableText("plot", value("plot")).font(.body).lineSpacing(5)
            }
        }
        let credits = ["actorsText", "director", "maker", "label", "genresText", "series"].filter { !value($0).isEmpty }
        if !credits.isEmpty { fieldGrid(credits) }
        if value("plot").isEmpty && credits.isEmpty {
            Label(tr("addDetailsHint"), systemImage: "text.badge.plus")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
    }

    private var editForm: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text(tr("movieDetails")).font(.title2.weight(.semibold))
                Spacer()
                if !job.reviewSources.isEmpty { cachedResults }
            }
            ForEach(["id", "title", "originalTitle"], id: \.self) { field in editor(field) }
            fieldGrid(["actorsText", "director", "maker", "label", "releaseDate", "runtimeMinutes", "genresText", "rating"])
            editor("plot")
            if !value("series").isEmpty { fieldGrid(["series"]) }
        }.frame(maxWidth: 780).frame(maxWidth: .infinity)
    }

    @ViewBuilder private var notes: some View {
        if let url = URL(string: value("sourceUrl")), ["http", "https"].contains(url.scheme?.lowercased() ?? "") {
            Link(destination: url) { Label(tr("openSource"), systemImage: "arrow.up.right.square") }.font(.callout)
        }
        if job.hasFailedSources || value("id").isEmpty {
            HStack {
                Button(tr(value("id").isEmpty ? "field.id" : "retrySources")) {
                    if value("id").isEmpty { beginEditing("id") } else { store.search(retry: true) }
                }.disabled(!store.canAct)
                Button(tr("manualBrowserShort")) { store.openBrowser() }.disabled(!store.canOpenBrowser)
            }
        }
        if store.hasLowResolutionCover(job) {
            Label(tr("artworkLowResolution"), systemImage: "exclamationmark.triangle").foregroundStyle(FilmDesk.amber).font(.callout)
        }
        if !job.warnings.isEmpty {
            DisclosureGroup(tr("technicalDetails")) {
                Text(job.warnings.joined(separator: "\n")).font(.caption).textSelection(.enabled)
            }
        }
    }

    @ViewBuilder private var localStills: some View {
        // A short strip of local stills only. Opening a movie must never
        // initiate an extra online lookup or prefetch remote sample images.
        let samples = job.artwork.filter { $0["kind"].stringValue == "sample" && $0["source"].stringValue == "local" }
        if !samples.isEmpty {
            VStack(alignment: .leading, spacing: 11) {
                HStack {
                    Text(String(format: tr("localStillsCount"), samples.count)).font(.headline)
                    Spacer()
                    Button { gallery = .sample } label: {
                        HStack(spacing: 4) { Text(tr("chooseImages")); Image(systemName: "chevron.right").font(.caption) }
                    }.buttonStyle(.plain).foregroundStyle(FilmDesk.accent).font(.callout)
                }
                GeometryReader { proxy in
                    let count = proxy.size.width < 530 ? 3 : 5
                    let width = (proxy.size.width - CGFloat(count - 1) * 10) / CGFloat(count)
                    HStack(spacing: 10) {
                        ForEach(samples.prefix(count), id: \.artworkIdentity) { sample in
                            Button { store.openArtwork(sample, job: job) } label: {
                                DeskArtwork(job: job, art: sample, height: min(99, width * 0.61), fill: true)
                            }.buttonStyle(.plain).frame(width: width)
                                .accessibilityLabel(tr("viewArtwork") + " · " + tr("artwork.sample"))
                        }
                    }
                }.frame(height: 100)
            }.disabled(!store.canAct)
        }
    }

    private var fileBar: some View {
        HStack(spacing: 12) {
            Image(systemName: job.lookupOnly ? "magnifyingglass" : "film")
                .font(.title3).foregroundStyle(FilmDesk.accent)
            VStack(alignment: .leading, spacing: 2) {
                Text(tr(job.lookupOnly ? "lookupByID" : "videoFile")).font(.caption).foregroundStyle(.secondary)
                if let path = job.videoPaths.first {
                    Menu {
                        ForEach(job.videoPaths, id: \.self) { path in
                            Button(URL(fileURLWithPath: path, isDirectory: false).lastPathComponent) { store.reveal(path) }
                        }
                    } label: { Text(URL(fileURLWithPath: path, isDirectory: false).lastPathComponent).lineLimit(1).truncationMode(.middle) }
                        .menuStyle(.borderlessButton).fixedSize(horizontal: false, vertical: true).help(path + "\n" + tr("showFinder"))
                } else { Text(tr("unlinkedMovie")).font(.callout) }
            }
            Spacer(minLength: 0)
            if job.lookupOnly {
                Button(tr("attachVideo")) { store.attachVideo(to: job.jobID) }.disabled(!store.canAct)
            } else {
                Button { store.saveActionTargets() } label: {
                    Label(store.saveActionLabel, systemImage: store.skipSavePreview ? "square.and.arrow.down" : "doc.text.magnifyingglass")
                }.buttonStyle(DeskPrimaryButton()).fixedSize().disabled(!store.canPreviewActionTargets)
            }
        }
    }

    private func beginEditing(_ field: String? = nil) {
        guard store.canAct else { return }
        focusField = field
        editing = true
    }

    private func editableText(_ field: String, _ text: String) -> some View {
        Button { beginEditing(field) } label: {
            Text(text.isEmpty ? "—" : text).multilineTextAlignment(.leading).fixedSize(horizontal: false, vertical: true)
        }
        .buttonStyle(.plain).disabled(!store.canAct)
        .accessibilityLabel(tr("field." + field)).accessibilityValue(text)
        .help(tr("editDetails") + " · " + tr("field." + field))
    }

    private func editor(_ field: String) -> some View {
        MetadataFieldView(field: field, job: job)
            .id(field)
            .onAppear {
                guard focusField == field else { return }
                DispatchQueue.main.async {
                    guard focusField == field, editing, store.selectedID == job.jobID else { return }
                    let view = store.editorSession(field: field, jobID: job.jobID).textView
                    view.window?.makeFirstResponder(view)
                    focusField = nil
                }
            }
    }

    private func fieldGrid(_ fields: [String]) -> some View {
        LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())], alignment: .leading, spacing: 16) {
            ForEach(fields, id: \.self) { field in
                let readOnly = field == "series"
                if editing && !readOnly {
                    editor(field)
                } else {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(tr("field." + field)).font(.callout.weight(.medium)).foregroundStyle(.secondary)
                        if readOnly { Text(value(field)).font(.callout).textSelection(.enabled) }
                        else { editableText(field, value(field)).font(.body) }
                    }.frame(maxWidth: .infinity, alignment: .leading)
                }
            }
        }
    }

    private var cachedResults: some View {
        let current = store.reviewSource(job)
        return Menu {
            ForEach(job.reviewSources, id: \.self) { source in
                Button {
                    store.selectReviewSource(source, jobID: job.jobID, metadataOnly: true)
                } label: {
                    if current == source { Label(sourceName(source), systemImage: "checkmark") }
                    else { Text(sourceName(source)) }
                }.disabled(current == source)
            }
        } label: {
            Text(tr("resultSource") + " · " + (current.isEmpty ? tr("reviewSourceMixed") : sourceName(current)))
        }.menuStyle(.borderlessButton).fixedSize().font(.caption).help(tr("reviewSourceHelp")).disabled(!store.canAct)
    }
}

func sourceName(_ name: String) -> String {
    switch name {
    case "local", "local-nfo": tr("localSource")
    case "libredmm": "LibreDMM"
    case "r18dev": "R18.dev"
    case "javlibrary": "JAVLibrary"
    default: name
    }
}

extension JSONValue {
    var artworkIdentity: String { self["artworkId"].stringValue }
}

struct ArtworkSourcePicker: View {
    @EnvironmentObject var store: WorkspaceStore
    let job: MovieJobSnapshot
    var fromViewer = false
    var compact = false
    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Picker(tr("source"), selection: Binding(get: { fromViewer ? store.viewerSource : store.artworkSource(job) }, set: { store.selectArtworkSource($0, jobID: job.jobID, fromViewer: fromViewer) })) {
                Text(tr("artworkAllSources")).tag("")
                ForEach(ArtworkReviewPolicy.sources(job.artwork).filter { $0 != "sources" }, id: \.self) { source in
                    Text(source == "local" ? tr("localSource") : source).tag(source)
                }
            }.frame(maxWidth: 340).disabled(store.working || store.statusUnconfirmed)
            if !compact { Text(tr("artworkSourceSelectionNote")).font(.caption).foregroundStyle(.secondary) }
        }
    }
}

struct MetadataFieldView: View {
    @EnvironmentObject var store: WorkspaceStore
    let field: String
    let job: MovieJobSnapshot
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack { Text(tr("field." + field)).font(.caption.weight(.medium)).foregroundStyle(.secondary); Spacer(); CandidateButton(field: field, job: job) }
            NativeMetadataEditor(session: store.editorSession(field: field, jobID: job.jobID), value: store.value(field, job: job), label: tr("field." + field), editable: store.canAct, multiline: field == "plot") { store.edit(field, value: $0, job: job) }
                .fieldSurface().id(job.jobID + "/" + field).frame(height: field == "plot" ? 100 : field == "title" ? 48 : 32)
        }
    }
}

struct CandidateButton: View {
    @EnvironmentObject var store: WorkspaceStore
    let field: String
    let job: MovieJobSnapshot
    @ViewState<Bool> private var expanded = false
    var candidates: [JSONValue] { job.candidates.filter { $0["field"].stringValue == field } }
    var body: some View {
        if !candidates.isEmpty {
            Button { expanded.toggle() } label: { Image(systemName: "square.stack.3d.up").font(.caption) }.buttonStyle(.plain).help(tr("compareSources")).accessibilityLabel(tr("compareSources"))
                .popover(isPresented: $expanded) {
                    VStack(alignment: .leading, spacing: 12) {
                        Text(tr("compareSources") + " · " + tr("field." + field)).font(.headline)
                        ForEach(Array(candidates.enumerated()), id: \.offset) { _, candidate in
                            VStack(alignment: .leading, spacing: 6) {
                                HStack { Text(metadataSourceLabel(source: candidate["source"].stringValue, displayName: candidate["sourceDisplayName"].stringValue)).font(.caption).foregroundStyle(.secondary); Spacer(); if candidate["selected"].boolValue { Image(systemName: "checkmark") } }
                                Text(candidate["value"].stringValue).lineLimit(6).textSelection(.enabled)
                                Button(tr("useValue")) { store.selectCandidate(candidate, jobID: job.jobID); expanded = false }.disabled(store.working)
                            }
                            Divider()
                        }
                    }.padding(18).frame(width: 380)
                }
        }
    }
}

private func metadataSourceLabel(source: String, displayName: String) -> String {
    switch source {
    case "local-nfo": return tr("source.localNfo")
    case "manual": return tr("source.manual")
    default: return displayName.isEmpty ? (source.isEmpty ? tr("localAndManual") : source) : displayName
    }
}

enum SourceProfileFields {
    static let fields: [(key: String, label: String)] = [
        ("titleSource", "field.title"), ("originalTitleSource", "field.originalTitle"),
        ("releaseDateSource", "field.releaseDate"), ("runtimeSource", "field.runtimeMinutes"),
        ("makerSource", "field.maker"), ("directorSource", "field.director"),
        ("labelSource", "field.label"), ("actorsSource", "field.actorsText"),
        ("genresSource", "field.genresText"), ("plotSource", "field.plot"),
        ("ratingSource", "field.rating"), ("artworkSource", "artwork")
    ]
    static var defaults: [String: String] { Dictionary(uniqueKeysWithValues: fields.map { ($0.key, "libredmm") }) }
    static func normalized(_ profile: [String: String]) -> [String: String] {
        Dictionary(uniqueKeysWithValues: fields.map { ($0.key, profile[$0.key] == "r18dev" ? "r18dev" : "libredmm") })
    }
}

struct SourceProfileView: View {
    @EnvironmentObject var store: WorkspaceStore
    @ViewState private var draft = SourceProfileFields.defaults
    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(tr("configureSources")).font(.title2.weight(.semibold))
            Text(tr("customSourcesHint")).font(.callout).foregroundStyle(.secondary)
            Form {
                ForEach(SourceProfileFields.fields, id: \.key) { field in
                    Picker(tr(field.label), selection: Binding(get: { draft[field.key] ?? "libredmm" }, set: { draft[field.key] = $0 })) {
                        Text("LibreDMM").tag("libredmm")
                        Text("R18.dev").tag("r18dev")
                    }
                }
            }.formStyle(.grouped)
            HStack {
                Button(tr("cancel")) { store.showingSourceProfile = false }.keyboardShortcut(.cancelAction)
                Spacer()
                Button(tr("save")) {
                    store.sourceProfile = SourceProfileFields.normalized(draft)
                    store.sourceMode = "custom"
                    store.showingSourceProfile = false
                }.buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction)
            }
        }.padding(22).frame(width: 510, height: 610).onAppear { draft = store.sourceProfile }
    }
}
