import AVKit
import SwiftUI

/// The Converter's Cut: a player to find the spots, Set Start / Set End, and the list of parts to keep or take out.
struct CutEditor: View {
    let file: String
    @Binding var parts: [MediaPart]
    @Binding var remove: Bool
    @State private var player = AVPlayer()
    @State private var from = ""
    @State private var to = ""
    @State private var length = 0.0
    @State private var problem: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            VideoPlayer(player: player)
                .frame(width: 400, height: Converter.kind(file) == .video ? 225 : 60)
                .clipShape(RoundedRectangle(cornerRadius: 6))
            HStack {
                Button("◀ 1 s") { nudge(-1) }
                Button("1 s ▶") { nudge(1) }
                Button("Set start") { from = Self.clock(now) }
                Button("Set end") { to = Self.clock(now) }
                if length > 0 { Text("Length \(Self.clock(length))").foregroundStyle(.secondary).monospacedDigit() }
            }
            HStack {
                Text("From"); TextField("0:10", text: $from).frame(width: 80)
                Text("to"); TextField("0:45", text: $to).frame(width: 80)
                Button("Add part") { _ = addPart() }
            }
            ForEach(Array(parts.enumerated()), id: \.offset) { i, p in
                HStack {
                    Text("\(Self.clock(p.start)) – \(Self.clock(p.end))   (\(Self.clock(p.end - p.start)))").monospacedDigit()
                    Button { parts.remove(at: i) } label: { Image(systemName: "minus.circle") }.buttonStyle(.plain).help("Remove part")
                }
            }
            Picker("", selection: $remove) {
                Text("Keep only these parts").tag(false)
                Text("Take these parts out").tag(true)
            }
            .pickerStyle(.radioGroup).labelsHidden()
            Text("Keep: only the parts in the list are saved, joined in time order. Take out: the parts are removed and the rest is joined. The preview plays files the Mac can play (MP4, MOV, M4A, MP3, WAV…); for others, type the times.")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .onAppear(perform: load)
        .onChange(of: file) { _ in load() }
        .onDisappear { player.pause() }
        .alert(problem ?? "", isPresented: Binding(get: { problem != nil }, set: { if !$0 { problem = nil } })) { Button("OK") { problem = nil } }
    }

    private var now: Double {
        let t = player.currentTime().seconds
        return t.isFinite ? (t * 10).rounded() / 10 : 0
    }

    private func nudge(_ seconds: Double) {
        let t = max(0, min(length > 0 ? length : .greatestFiniteMagnitude, now + seconds))
        player.seek(to: CMTime(seconds: t, preferredTimescale: 600), toleranceBefore: .zero, toleranceAfter: .zero)
    }

    private func load() {
        player.pause()
        let url = URL(fileURLWithPath: file)
        player.replaceCurrentItem(with: AVPlayerItem(url: url))
        parts = []
        length = 0
        Task {
            if let d = try? await AVURLAsset(url: url).load(.duration), d.seconds.isFinite { length = d.seconds }
        }
    }

    /// Adds the From/To typed (or set) as a part; false when they don't make one.
    func addPart() -> Bool {
        let start = Converter.parseTime(from) ?? 0
        let end = Converter.parseTime(to) ?? (length > 0 ? length : nil)
        guard let end, end > start else { problem = "Set where the part starts and ends (the end after the start)."; return false }
        parts.append(MediaPart(start: start, end: end))
        from = ""; to = ""
        return true
    }

    static func clock(_ s: Double) -> String {
        let tenths = Int((max(0, s) * 10).rounded())
        let h = tenths / 36000, m = tenths / 600 % 60, sec = tenths / 10 % 60, t = tenths % 10
        return h > 0 ? String(format: "%d:%02d:%02d.%d", h, m, sec, t) : String(format: "%d:%02d.%d", m, sec, t)
    }
}
