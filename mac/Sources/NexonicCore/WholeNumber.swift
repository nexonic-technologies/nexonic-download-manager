import Foundation

/// A decimal number as a whole number, or nil when it is not finite or too big. Swift stops the app when Int64(…) or
/// Int(…) gets such a value, so numbers that come from outside (feeds, video sites, typed fields) go through this.
public func wholeNumber(_ value: Double) -> Int64? {
    value.isFinite && value > -9.0e18 && value < 9.0e18 ? Int64(value) : nil
}
