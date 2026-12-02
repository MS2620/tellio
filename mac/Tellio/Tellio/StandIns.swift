import Foundation
import Security

/// The Mac has no Top Shelf, but the shared code calls this.
enum TopShelfPublisher {
    static func publish() {}
}

/// Where logins and tokens are kept, in place of Sources/Core/Keychain.swift.
///
/// To the Keychain, every new build looks like a different app, so macOS would ask for your
/// password after each change. Debug builds use a file in Tellio's own folder instead.
/// It isn't encrypted. Release builds use the real Keychain.
enum Keychain {
    #if DEBUG
    private static let lock = NSLock()
    private static let file = URL.applicationSupportDirectory.appending(path: "DebugLogins.plist")

    private static func load() -> [String: Data] {
        guard let data = try? Data(contentsOf: file) else { return [:] }
        return (try? PropertyListDecoder().decode([String: Data].self, from: data)) ?? [:]
    }

    static func setData(_ data: Data?, for key: String) {
        lock.lock()
        defer { lock.unlock() }
        var logins = load()
        if let data, !data.isEmpty { logins[key] = data } else { logins[key] = nil }
        guard let contents = try? PropertyListEncoder().encode(logins) else { return }
        try? FileManager.default.createDirectory(at: URL.applicationSupportDirectory, withIntermediateDirectories: true)
        FileManager.default.createFile(atPath: file.path, contents: contents, attributes: [.posixPermissions: 0o600])
    }

    static func data(for key: String) -> Data? {
        lock.lock()
        defer { lock.unlock() }
        return load()[key]
    }
    #else
    private static func query(_ key: String) -> [String: Any] {
        [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: "com.mauro.tellio",
            kSecAttrAccount as String: key,
        ]
    }

    static func setData(_ data: Data?, for key: String) {
        SecItemDelete(query(key) as CFDictionary)
        guard let data, !data.isEmpty else { return }
        var item = query(key)
        item[kSecValueData as String] = data
        SecItemAdd(item as CFDictionary, nil)
    }

    static func data(for key: String) -> Data? {
        var search = query(key)
        search[kSecReturnData as String] = true
        search[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: AnyObject?
        guard SecItemCopyMatching(search as CFDictionary, &result) == errSecSuccess else { return nil }
        return result as? Data
    }
    #endif

    static func set(_ value: String, for key: String) {
        setData(value.isEmpty ? nil : Data(value.utf8), for: key)
    }

    static func string(for key: String) -> String? {
        data(for: key).map { String(decoding: $0, as: UTF8.self) }
    }

    static func setCodable<T: Encodable>(_ value: T, for key: String) {
        setData(try? JSONEncoder().encode(value), for: key)
    }

    static func codable<T: Decodable>(_ type: T.Type, for key: String) -> T? {
        data(for: key).flatMap { try? JSONDecoder().decode(T.self, from: $0) }
    }
}
