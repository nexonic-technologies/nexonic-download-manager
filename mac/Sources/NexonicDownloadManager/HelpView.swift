import AppKit
import SwiftUI

/// Links shown in the About window and the Help menu.
enum AppLinks {
    static let author = "Nexonic Technologies"
    static let company = URL(string: "https://nexonictechnologies.com")!
    static let website = URL(string: "https://nexonictechnologies.com/project/ndm/")!
    static let github = URL(string: "https://github.com/nexonic-technologies")!
    static let project = URL(string: "https://github.com/nexonic-technologies/nexonic-download-manager")!
    static let onlineHelp = URL(string: "https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/docs/HELP.md")!
    static let releases = URL(string: "https://github.com/nexonic-technologies/nexonic-download-manager/releases/latest")!
    static let reportProblem = URL(string: "https://github.com/nexonic-technologies/nexonic-download-manager/issues/new")!
    static let terms = URL(string: "https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/TERMS.md")!
    static let license = URL(string: "https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/LICENSE")!
    static let support = URL(string: "https://www.patreon.com/Shahrukhalid")!
    /// The organization page, where people can follow Nexonic for new releases.
    static let follow = URL(string: "https://github.com/nexonic-technologies")!

    static var version: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "dev"
    }

    static func open(_ url: URL) { NSWorkspace.shared.open(url) }
}

struct HelpSection {
    let heading: String
    let text: String
}

struct HelpTopic: Identifiable, Hashable {
    let id: String
    let title: String
    let symbol: String
    let sections: [HelpSection]

    static func == (a: HelpTopic, b: HelpTopic) -> Bool { a.id == b.id }
    func hash(into h: inout Hasher) { h.combine(id) }
}

enum HelpContent {
    static let topics: [HelpTopic] = [
        HelpTopic(id: "start", title: "Getting Started", symbol: "star", sections: [
            HelpSection(heading: "Add a download", text: "Click Add URL (⌘N), paste one or more links and press Start Download. Links you copy are offered automatically when the Add window opens."),
            HelpSection(heading: "Pause and resume", text: "Select a download and press Stop or Resume. Downloads continue where they stopped, even after you quit the app or restart the Mac."),
            HelpSection(heading: "Find your files", text: "Finished files are saved in the folder chosen in the Add window (your Downloads folder by default). Double-click a download to open it, or right-click and choose Show in Finder."),
        ]),
        HelpTopic(id: "browser", title: "Browser Extension", symbol: "puzzlepiece.extension", sections: [
            HelpSection(heading: "Chrome, Edge, Brave and Opera", text: "Open the app once. Unzip NexonicExtension-Chrome.zip, open the browser's extensions page, turn on Developer mode, click Load unpacked and choose the folder. You can also save the extension folder from Settings, under Browsers & Command Line."),
            HelpSection(heading: "Firefox", text: "In Settings, Browsers & Command Line, choose Firefox Add-ons (or search for Nexonic on addons.mozilla.org) and click Add to Firefox. Firefox keeps the add-on up to date by itself."),
            HelpSection(heading: "Download and progress windows", text: "When you click a download link in the browser, the download window shows the file name, size, category and folder: choose Start Download, Download Later or Cancel. Each download you start gets its own progress window with the speed, time left, a speed graph and every connection. Turn either window off in Settings, General."),
            HelpSection(heading: "What it does", text: "Downloads from the browser are handed to the app automatically. Right-click a link and choose Download with Nexonic, or use the video button that appears on pages with video."),
        ]),
        HelpTopic(id: "video", title: "Saving Videos", symbol: "play.rectangle", sections: [
            HelpSection(heading: "From a website", text: "Click the video button the extension shows on the page, or paste the page link into Add URL. Videos are saved in the best available quality as .mp4."),
            HelpSection(heading: "Quality", text: "The download window and the Download this video button list the qualities the video is offered in. Pick one, or Sound only to save just the audio."),
            HelpSection(heading: "Streamed video", text: "Streams (.m3u8) are found by the extension, downloaded in parallel and joined into one .mp4. Copy-protected services are not supported."),
        ]),
        HelpTopic(id: "convert", title: "Converting Files", symbol: "arrow.triangle.2.circlepath", sections: [
            HelpSection(heading: "From the list", text: "Right-click a finished download, choose Convert and pick a format: videos to MP4 (H.264 or H.265), MKV, WebM, MOV, AVI, WMV, FLV, 3GP, an animated GIF or sound only; sounds to MP3, M4A, WAV, FLAC, OGG, Opus, WMA, AIFF, AC3 or an iPhone ringtone; pictures to JPG, PNG, WebP, BMP, TIFF, ICO, GIF or PDF; PDFs to text, Word or Excel."),
            HelpSection(heading: "The Converter", text: "Click Converter in the sidebar or the toolbar (⇧⌘E), drop files on it and choose what to do: convert, make smaller, cut a part, join, replace a video's sound, save pictures from a video, merge or split PDFs, keep or delete some pages, insert files into a PDF, or save each page as a picture. Office files become PDFs with LibreOffice, if installed; text files always."),
            HelpSection(heading: "Cut and split", text: "Choose Cut for one video or sound: play it, click Set start and Set end, then Add part (as many as you like). Keep only these parts saves them joined; Take these parts out removes them and joins the rest. Split into pieces makes a new file every few minutes or at the times you type."),
            HelpSection(heading: "Combine into one file", text: "Add PDFs, pictures, text and Office files, put them in order with the arrows, and choose Combine all into one PDF, or into one Word document (it keeps the layout with LibreOffice, else the text)."),
            HelpSection(heading: "From the browser", text: "In Chrome or Firefox, right-click a link, picture or video › Convert with Nexonic › MP4, MP3, JPG, PNG or PDF. The app downloads it to a temporary folder, converts it and keeps only the result in your download folder."),
            HelpSection(heading: "Edit and more options", text: "Resize, crop, turn, flip, black and white; speed, fades and frame rate; volume, even loudness, mono or no sound; a text or logo in a corner; subtitles as a track or drawn in; or a size in MB, such as 10 for Discord."),
            HelpSection(heading: "Your originals are kept", text: "Results are saved next to the original, or in the folder you chose, under a new name. A cancelled or failed conversion leaves nothing behind. Everything runs on your Mac."),
        ]),
        HelpTopic(id: "queues", title: "Queues and Scheduler", symbol: "calendar.badge.clock", sections: [
            HelpSection(heading: "Queues", text: "Put downloads in a queue to run them one after another or a few at a time. Right-click a download and choose Move to Queue."),
            HelpSection(heading: "Scheduler", text: "Start a queue at a set time, stop it at another, and optionally quit the app, sleep or shut down the Mac when it is done."),
        ]),
        HelpTopic(id: "tools", title: "Batch and Site Grabber", symbol: "square.stack.3d.down.right", sections: [
            HelpSection(heading: "Batch download", text: "Download a numbered series such as file01.jpg to file50.jpg by writing the link once with a pattern, for example file[01-50].jpg."),
            HelpSection(heading: "Site Grabber", text: "Enter a page address to list every file linked from it, filter by type and download the ones you check."),
        ]),
        HelpTopic(id: "settings", title: "Speed and Settings", symbol: "gearshape", sections: [
            HelpSection(heading: "Faster downloads", text: "Each file is split into parts that download at the same time. Change Connections per download in Settings (up to 32)."),
            HelpSection(heading: "Speed limit", text: "Set a limit for all downloads in Settings, or for one download in its Properties."),
            HelpSection(heading: "Proxy and sign-in", text: "Set a proxy in Settings. For password-protected downloads, add the user name and password in the Add window or under Properties."),
        ]),
        HelpTopic(id: "cli", title: "Command Line", symbol: "terminal", sections: [
            HelpSection(heading: "Install", text: "Open Settings, go to Browsers & Command Line and click Install ndm Command…. Then open Terminal and type ndm help."),
            HelpSection(heading: "Examples", text: "ndm https://example.com/file.zip adds a download. ndm https://example.com/file.zip --queue Night adds it to a queue, and ndm help lists every option."),
        ]),
        HelpTopic(id: "trouble", title: "Troubleshooting", symbol: "wrench.and.screwdriver", sections: [
            HelpSection(heading: "A link has expired", text: "Right-click the download, choose Refresh Link and paste a fresh link. The download continues without starting over."),
            HelpSection(heading: "macOS won't open the app", text: "Install or update with one Terminal command and macOS won't ask: curl -fsSL https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/site/install.sh | bash — otherwise open System Settings, then Privacy & Security, and click Open Anyway. On macOS 13 and 14 you can also right-click the app and choose Open."),
            HelpSection(heading: "macOS says the app is damaged", text: "Open Terminal and run: xattr -cr \"/Applications/Nexonic Download Manager.app\" Then open the app again. This happens because the app is free and not sold through Apple."),
            HelpSection(heading: "The old icon still shows", text: "Install the new version over the old one in Applications, quit the app and open it again. Restarting the Mac refreshes the icon cache."),
            HelpSection(heading: "The browser doesn't hand over downloads", text: "Open the app once so it can register itself with your browsers, then restart the browser."),
            HelpSection(heading: "A video site stopped working", text: "The video engine updates itself every day. Try again later, and if it still fails, report the problem with the page link."),
            HelpSection(heading: "Updating the app", text: "When a new version is released, the app tells you when it opens, with what's new. Choose Update Now to install it (the app closes, updates and opens again), Remind Me Later, or Skip This Version. You can also use Check for Updates in the menu, or turn the check off in Settings."),
        ]),
        HelpTopic(id: "keys", title: "Keyboard Shortcuts", symbol: "keyboard", sections: [
            HelpSection(heading: "Downloads", text: "⌘N  Add URL\n⇧⌘P  Stop all\n⇧⌘R  Resume all\n⌘,  Settings\n⌘?  Help"),
        ]),
    ]
}

/// The in-app Help window: works offline, with a sidebar of topics.
struct HelpView: View {
    @State private var selection: HelpTopic? = HelpContent.topics.first

    var body: some View {
        NavigationSplitView {
            List(HelpContent.topics, selection: $selection) { topic in
                Label(topic.title, systemImage: topic.symbol).tag(topic)
            }
            .navigationSplitViewColumnWidth(min: 190, ideal: 210)
        } detail: {
            ScrollView {
                if let topic = selection {
                    VStack(alignment: .leading, spacing: 18) {
                        Label(topic.title, systemImage: topic.symbol).font(.largeTitle.weight(.semibold))
                        ForEach(topic.sections, id: \.heading) { section in
                            VStack(alignment: .leading, spacing: 6) {
                                Text(section.heading).font(.headline)
                                Text(section.text).foregroundStyle(.secondary).textSelection(.enabled)
                                    .fixedSize(horizontal: false, vertical: true)
                            }
                        }
                        Divider().padding(.top, 8)
                        HStack(spacing: 16) {
                            Button("Online Help") { AppLinks.open(AppLinks.onlineHelp) }
                            Button("Report a Problem") { AppLinks.open(AppLinks.reportProblem) }
                            Button("Check for Updates") { Updater.check(manual: true) }
                        }
                        .buttonStyle(.link)
                    }
                    .padding(28)
                    .frame(maxWidth: 640, alignment: .leading)
                }
            }
        }
        .frame(minWidth: 720, minHeight: 460)
    }
}

/// A designed About window with version, author and links.
struct AboutView: View {
    var body: some View {
        VStack(spacing: 10) {
            AnimatedLogo().frame(width: 132, height: 132)
            Text("Nexonic Download Manager").font(.title2.weight(.semibold))
            Text("Version \(AppLinks.version)").foregroundStyle(.secondary)
            Text("Free, open-source download manager for Mac, Windows, Linux, Android, iPhone and iPad.")
                .font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
            HStack(spacing: 4) {
                Text("Made by")
                Link(AppLinks.author, destination: AppLinks.company)
            }
            .padding(.top, 6)
            HStack(spacing: 14) {
                Link("Website", destination: AppLinks.website)
                Link("GitHub", destination: AppLinks.github)
                Link("Source Code", destination: AppLinks.project)
                Link("Report a Problem", destination: AppLinks.reportProblem)
            }
            HStack(spacing: 16) {
                Link(destination: AppLinks.follow) { Label("Follow on GitHub", systemImage: "person.badge.plus") }
                Link(destination: AppLinks.support) { Label("Support the Project", systemImage: "heart") }
            }
                .padding(.top, 2)
            .font(.callout)
            Divider().padding(.vertical, 4)
            HStack(spacing: 4) {
                Text("© 2026 \(AppLinks.author).")
                Link("License: MIT or Apache-2.0", destination: AppLinks.license)
                Text("·")
                Link("Terms of Use", destination: AppLinks.terms)
            }
            .font(.caption).foregroundStyle(.secondary)
            Button("Check for Updates") { Updater.check(manual: true) }.padding(.top, 4)
        }
        .padding(28)
        .frame(width: 420)
    }
}

/// The app icon in About, alive: it floats gently, catches a light sweep now and then, tilts towards the pointer and
/// spins with a ripple when clicked. Still when the Mac's Reduce Motion setting is on.
struct AnimatedLogo: View {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var appeared = false
    @State private var tilt = CGSize.zero
    @State private var hovering = false
    @State private var spin = 0.0
    @State private var ripple = true  // true = finished (invisible)
    @State private var pressed = false

    var body: some View {
        TimelineView(.animation(minimumInterval: 1.0 / 60, paused: reduceMotion)) { context in
            let t = context.date.timeIntervalSinceReferenceDate
            let float = reduceMotion ? 0 : sin(t * 1.6) * 4
            let sweep = (t.truncatingRemainder(dividingBy: 4.5)) / 4.5  // a light passes every few seconds
            ZStack {
                // Soft glow in the logo's colours, breathing slowly.
                Circle()
                    .fill(RadialGradient(colors: [Color(red: 0.35, green: 0.45, blue: 1).opacity(0.45), Color(red: 0.75, green: 0.3, blue: 1).opacity(0.15), .clear],
                                         center: .center, startRadius: 4, endRadius: 66))
                    .scaleEffect(reduceMotion ? 1 : 1 + 0.06 * sin(t * 1.1) + (hovering ? 0.08 : 0))
                    .blur(radius: 6)
                // The ripple after a click.
                Circle()
                    .stroke(LinearGradient(colors: [.blue, .purple], startPoint: .leading, endPoint: .trailing), lineWidth: 3)
                    .frame(width: 96, height: 96)
                    .scaleEffect(ripple ? 1.45 : 0.9)
                    .opacity(ripple ? 0 : 0.9)
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable()
                    .frame(width: 96, height: 96)
                    .overlay(
                        // The light sweep, only over the icon itself.
                        LinearGradient(colors: [.clear, .white.opacity(reduceMotion ? 0 : 0.35), .clear], startPoint: .leading, endPoint: .trailing)
                            .frame(width: 40)
                            .rotationEffect(.degrees(20))
                            .offset(x: CGFloat(sweep) * 220 - 110)
                            .mask(Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 96, height: 96))
                            .allowsHitTesting(false)
                    )
                    .shadow(color: Color.purple.opacity(hovering ? 0.45 : 0.25), radius: hovering ? 14 : 8, y: 4)
                    .rotation3DEffect(.degrees(Double(tilt.width) * 16), axis: (x: 0, y: 1, z: 0), perspective: 0.6)
                    .rotation3DEffect(.degrees(Double(-tilt.height) * 16), axis: (x: 1, y: 0, z: 0), perspective: 0.6)
                    .rotation3DEffect(.degrees(spin), axis: (x: 0, y: 1, z: 0))
                    .scaleEffect((appeared ? 1 : 0.6) * (pressed ? 0.92 : hovering ? 1.05 : 1))
                    .opacity(appeared ? 1 : 0)
                    .offset(y: float)
            }
        }
        .contentShape(Circle())
        .onContinuousHover { phase in
            guard !reduceMotion else { return }
            switch phase {
            case .active(let p):
                // -0.5…0.5 from the centre, so the icon leans towards the pointer.
                withAnimation(.interactiveSpring(response: 0.35, dampingFraction: 0.7)) {
                    hovering = true
                    tilt = CGSize(width: p.x / 132 - 0.5, height: p.y / 132 - 0.5)
                }
            case .ended:
                withAnimation(.spring(response: 0.6, dampingFraction: 0.6)) { hovering = false; tilt = .zero }
            }
        }
        .simultaneousGesture(DragGesture(minimumDistance: 0)
            .onChanged { _ in withAnimation(.easeOut(duration: 0.12)) { pressed = true } }
            .onEnded { _ in
                withAnimation(.spring(response: 0.4, dampingFraction: 0.5)) { pressed = false }
                guard !reduceMotion else { return }
                withAnimation(.spring(response: 0.9, dampingFraction: 0.75)) { spin += 360 }
                ripple = false
                DispatchQueue.main.async { withAnimation(.easeOut(duration: 0.9)) { ripple = true } }
            })
        .onAppear {
            if reduceMotion { appeared = true; return }
            withAnimation(.spring(response: 0.7, dampingFraction: 0.55).delay(0.05)) { appeared = true }
        }
        .accessibilityElement()
        .accessibilityLabel("Nexonic Download Manager")
        .accessibilityAddTraits(.isImage)
    }
}
