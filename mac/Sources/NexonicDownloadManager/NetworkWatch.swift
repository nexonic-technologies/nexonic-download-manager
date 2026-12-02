import Foundation
import Network

/// Calls back whenever the network is usable again (also once at the start), so downloads waiting after a temporary
/// problem don't sit out the rest of their wait. Kept in its own file: the app's own `Network` helpers share the name
/// of Apple's framework.
final class NetworkWatch: @unchecked Sendable {
    private let monitor = NWPathMonitor()

    init(_ back: @escaping @Sendable () -> Void) {
        monitor.pathUpdateHandler = { path in if path.status == .satisfied { back() } }
        monitor.start(queue: DispatchQueue(label: "nexonic.network-watch"))
    }

    deinit { monitor.cancel() }
}
