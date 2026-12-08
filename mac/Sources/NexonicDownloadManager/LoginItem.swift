import Foundation
import ServiceManagement

/// Settings → General → Open at login: the app is one of this Mac's Login Items (macOS keeps the list in System
/// Settings → General → Login Items, where it can be turned off too). The system's own state is the setting.
enum LoginItem {
    static var isOn: Bool { SMAppService.mainApp.status == .enabled }

    /// True when the change was made; macOS can refuse (for example for a copy run from a disk image).
    @discardableResult static func set(_ on: Bool) -> Bool {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            return true
        } catch {
            return false
        }
    }
}
