import SwiftUI
#if SWIFT_PACKAGE
import WorkerKit
#endif

enum FilmDesk {
    static let accent = Color(light: (0.22, 0.32, 0.69), dark: (0.64, 0.73, 1))
    static let action = Color(light: (0.23, 0.33, 0.72), dark: (0.30, 0.40, 0.78))
    static let amber = Color(light: (0.71, 0.40, 0.06), dark: (1, 0.74, 0.37))
    static let paper = Color(light: (0.988, 0.988, 0.993), dark: (0.113, 0.12, 0.15))
    static let shelf = Color(light: (0.937, 0.944, 0.963), dark: (0.088, 0.094, 0.119))
    static let surface = Color(light: (1, 1, 1), dark: (0.16, 0.17, 0.203))
    static let inset = Color(light: (0.965, 0.970, 0.984), dark: (0.132, 0.14, 0.173))
    static let line = Color.primary.opacity(0.10)
}

private extension Color {
    init(light: (CGFloat, CGFloat, CGFloat), dark: (CGFloat, CGFloat, CGFloat)) {
        self.init(nsColor: NSColor(name: nil) { appearance in
            let rgb = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? dark : light
            return NSColor(srgbRed: rgb.0, green: rgb.1, blue: rgb.2, alpha: 1)
        })
    }
}

struct DeskPrimaryButton: ButtonStyle {
    @Environment(\.isEnabled) private var enabled
    var large = false
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(large ? .body.weight(.semibold) : .callout.weight(.semibold))
            .padding(.horizontal, large ? 18 : 13)
            .frame(minHeight: large ? 36 : 29)
            .foregroundStyle(enabled ? Color.white : Color.secondary)
            .background {
                RoundedRectangle(cornerRadius: large ? 10 : 8, style: .continuous)
                    .fill((enabled ? FilmDesk.action : Color.secondary.opacity(0.13)).gradient)
                    .shadow(color: .black.opacity(enabled ? 0.10 : 0), radius: 2, y: 1)
            }
            .brightness(configuration.isPressed ? -0.08 : 0)
            .contentShape(Rectangle())
    }
}

// Three small screen prints, drawn at the window's backing scale. This is
// deliberately separate from the real poster views and their preview leases.
private struct FilmPrint: View {
    let scene: Int
    var body: some View {
        Canvas { context, size in
            context.scaleBy(x: size.width / 108, y: size.height / 150)
            let sky: [Color] = [
                Color(red: 0.15, green: 0.43, blue: 0.54),
                Color(red: 0.85, green: 0.36, blue: 0.21),
                Color(red: 0.09, green: 0.13, blue: 0.34)
            ]
            let horizon = [Color.mint, .orange, Color(red: 0.56, green: 0.65, blue: 0.96)][scene]
            let ink = Color(red: 0.055, green: 0.09, blue: 0.205)
            let gold = Color(red: 1, green: 0.84, blue: 0.56)
            func rect(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ fill: Color) {
                context.fill(Path(CGRect(x: x, y: y, width: w, height: h)), with: .color(fill))
            }
            func shape(_ points: [CGPoint], _ fill: Color) {
                var path = Path()
                path.addLines(points); path.closeSubpath()
                context.fill(path, with: .color(fill))
            }
            context.fill(Path(CGRect(x: 0, y: 0, width: 108, height: 150)), with: .linearGradient(
                Gradient(colors: [sky[scene], horizon]), startPoint: .zero, endPoint: CGPoint(x: 0, y: 108)))
            let x: CGFloat = scene == 0 ? 17 : 59
            context.fill(Path(ellipseIn: CGRect(x: x, y: 22, width: 32, height: 32)), with: .color(gold))
            if scene == 2 {
                for point in [CGPoint(x: 20, y: 17), .init(x: 43, y: 28), .init(x: 12, y: 52), .init(x: 94, y: 12), .init(x: 55, y: 10)] {
                    rect(point.x, point.y, 1.5, 1.5, .white)
                }
                shape([.init(x: 36, y: 55), .init(x: 108, y: 41), .init(x: 108, y: 67)], gold.opacity(0.32))
            }
            for i in 0..<3 {
                let level = CGFloat(64 + i * 15)
                var p = Path()
                p.move(to: CGPoint(x: 0, y: level))
                p.addCurve(to: CGPoint(x: 108, y: level + 4), control1: CGPoint(x: 36, y: level + (i == 1 ? 26 : -26)),
                           control2: CGPoint(x: 68, y: level + (i == 1 ? -32 : 35)))
                p.addLine(to: CGPoint(x: 108, y: 150)); p.addLine(to: CGPoint(x: 0, y: 150)); p.closeSubpath()
                context.fill(p, with: .color(ink.opacity(0.30 + Double(i) * 0.23)))
            }
            if scene == 2 {
                shape([.init(x: 23, y: 97), .init(x: 28, y: 58), .init(x: 38, y: 58), .init(x: 43, y: 97)], .white)
                rect(26, 58, 14, 4, ink); rect(28, 51, 10, 7, gold)
                shape([.init(x: 24, y: 51), .init(x: 33, y: 44), .init(x: 42, y: 51)], ink)
                rect(31, 73, 3, 5, ink)
                shape([.init(x: 0, y: 94), .init(x: 34, y: 89), .init(x: 80, y: 111), .init(x: 0, y: 112)], ink)
            }
            rect(0, 107, 108, 43, ink)
            for line in 0..<6 {
                let width = CGFloat(11 + line * 6)
                rect(75 - width / 2, 111 + CGFloat(line * 4), width, 1, horizon.opacity(0.8))
            }
            for i in 0..<10 { rect(CGFloat(7 + i * 10), 141, 5, 3.5, .white.opacity(0.7)) }
        }
        .frame(width: 108, height: 150)
        .clipShape(RoundedRectangle(cornerRadius: 7))
        .padding(4).background(Color.white, in: RoundedRectangle(cornerRadius: 10))
        .shadow(color: .black.opacity(0.15), radius: 10, y: 5)
    }
}

struct ImportDesk: View {
    @EnvironmentObject var store: WorkspaceStore
    var body: some View {
        VStack(spacing: 0) {
            ZStack {
                FilmPrint(scene: 0).rotationEffect(.degrees(-15)).offset(x: -73, y: 12)
                FilmPrint(scene: 1).rotationEffect(.degrees(15)).offset(x: 73, y: 12)
                FilmPrint(scene: 2)
            }.accessibilityHidden(true).padding(.bottom, 52)
            Text(tr("startWithMovie")).font(.system(size: 27, weight: .bold)).accessibilityAddTraits(.isHeader)
            Text(tr("importDeskHint")).foregroundStyle(.secondary).multilineTextAlignment(.center).padding(.top, 9)
            HStack(spacing: 16) {
                Button { store.chooseFiles() } label: {
                    Label(tr("addMovies"), systemImage: "folder.badge.plus")
                }.buttonStyle(DeskPrimaryButton(large: true))
                Button { store.showingLookup = true } label: {
                    Label(tr("lookupByID"), systemImage: "magnifyingglass")
                }.buttonStyle(.bordered).controlSize(.large).disabled(!store.capabilities["lookupById"].boolValue)
            }.disabled(!store.canImportFiles).padding(.top, 26)
            Text(tr("localFirst")).font(.callout).foregroundStyle(.secondary)
                .multilineTextAlignment(.center).padding(.top, 18)
        }
        .padding(32).frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(RadialGradient(colors: [FilmDesk.accent.opacity(0.075), FilmDesk.paper], center: UnitPoint(x: 0.5, y: 0.41), startRadius: 0, endRadius: 440))
    }
}

struct QuerySourcePicker: View {
    @EnvironmentObject var store: WorkspaceStore
    var compact = false
    var body: some View {
        if compact {
            Menu {
                picker
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: "globe").foregroundStyle(FilmDesk.accent)
                    Text(store.sourceMode == "custom" ? tr("customSources") : sourceName(store.sourceMode))
                        .foregroundStyle(.primary).fontWeight(.medium)
                }.padding(.vertical, 5).contentShape(Rectangle())
            }.menuStyle(.borderlessButton).menuIndicator(.visible).fixedSize()
                .help(tr("querySource")).accessibilityLabel(tr("querySource"))
                .accessibilityValue(store.sourceMode == "custom" ? tr("customSources") : sourceName(store.sourceMode))
        } else { picker }
    }
    private var picker: some View {
        Picker(tr("querySource"), selection: $store.sourceMode) {
            Text("LibreDMM").tag("libredmm")
            Text("R18.dev").tag("r18dev").disabled(!store.capabilities["searchR18Dev"].boolValue)
            Text(tr("customSources")).tag("custom").disabled(!store.capabilities["searchR18Dev"].boolValue)
        }
    }
}

struct NumberLookup: View {
    @EnvironmentObject var store: WorkspaceStore
    @ViewState private var number = ""
    @FocusState private var focused: Bool
    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(tr("lookupByID")).font(.title2.weight(.semibold))
            TextField(tr("field.id"), text: $number).textFieldStyle(.roundedBorder).focused($focused)
            QuerySourcePicker()
            HStack { Spacer()
                Button(tr("cancel")) { store.showingLookup = false }.keyboardShortcut(.cancelAction)
                Button(tr("searchMetadata")) { store.lookupNumber(number) }.buttonStyle(.borderedProminent)
                    .keyboardShortcut(.defaultAction).disabled(number.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }.padding(22).frame(width: 370).onAppear { focused = true }
    }
}

// Both sheets share the same scroll behavior and row layout. Build the
// potentially long list of files only after the user opens a movie.
struct MovieDisclosureList<Rows: View>: View {
    var maxHeight: CGFloat = 380
    @ViewBuilder let rows: (ScrollViewProxy) -> Rows
    @ViewState private var listHeight: CGFloat = 128

    var body: some View {
        ScrollViewReader { reader in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 8) { rows(reader) }
                    .padding(3)
                    .onGeometryChange(for: CGFloat.self) { min(maxHeight, max(64, ceil($0.size.height))) } action: { listHeight = $0 }
            }.frame(height: listHeight).scrollBounceBehavior(.basedOnSize)
        }
    }
}

struct MovieDisclosureRow<Accessory: View, Details: View>: View {
    @EnvironmentObject var store: WorkspaceStore
    let jobID: String
    let reader: ScrollViewProxy
    var hasDetails = true
    @ViewBuilder let accessory: () -> Accessory
    @ViewBuilder let details: () -> Details
    @ViewState private var expanded = false
    @ViewState private var hovered = false

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            if hasDetails {
                Button { expanded.toggle() } label: { summary }
                    .buttonStyle(.plain).accessibilityValue(tr(expanded ? "expanded" : "collapsed"))
                    .background(hovered ? FilmDesk.accent.opacity(0.06) : .clear, in: RoundedRectangle(cornerRadius: 10))
                    .onHover { hovered = $0 }
                    .onChange(of: expanded) { _, isOpen in if isOpen { reader.scrollTo(jobID, anchor: .top) } }
            } else {
                summary
            }
            if expanded {
                Divider()
                details()
            }
        }
        .background(FilmDesk.surface, in: RoundedRectangle(cornerRadius: 10))
        .overlay { RoundedRectangle(cornerRadius: 10).strokeBorder(FilmDesk.line).allowsHitTesting(false) }
    }

    private var summary: some View {
        let job = store.jobWithID(jobID)
        let id = job?.metadata["id"].stringValue ?? ""
        let title = job.map { store.displayTitle(for: $0) } ?? store.jobLabel(jobID)
        return HStack(spacing: 10) {
            Image(systemName: expanded ? "chevron.down" : "chevron.right")
                .font(.caption.weight(.bold)).frame(width: 12).foregroundStyle(.secondary)
                .opacity(hasDetails ? 1 : 0).accessibilityHidden(true)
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
            accessory()
        }
        .padding(.horizontal, 14).padding(.vertical, 14)
        .frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
    }
}
