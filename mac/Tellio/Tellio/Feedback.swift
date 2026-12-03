import Foundation

/// Sends feedback to the Tellio feedback service, which opens a public GitHub issue for it. The
/// Mac's copy of Sources/Core/Feedback.swift; keep the two in step.
/// The contact field is kept private on the server and never posted.
enum FeedbackService {
    enum Kind: String, CaseIterable, Identifiable {
        case problem, idea, other
        var id: String { rawValue }
        var label: String {
            switch self {
            case .problem: String(localized: "Problem")
            case .idea: String(localized: "Idea")
            case .other: String(localized: "Something else")
            }
        }
    }

    struct Sent {
        let number: Int
    }

    struct Failure: LocalizedError {
        let message: String
        var errorDescription: String? { message }
    }

    /// FeedbackURL in Info.plist; empty for now, which turns feedback off.
    static var baseURL: URL? {
        let text = (Bundle.main.object(forInfoDictionaryKey: "FeedbackURL") as? String ?? "")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard text.hasPrefix("https://") else { return nil }
        return URL(string: text)
    }

    static var isAvailable: Bool { baseURL != nil }

    /// "macOS 27.2.1 · Mac14,2 · Tellio build 1". Nothing about accounts or what's watched.
    static var deviceDetails: String {
        let version = ProcessInfo.processInfo.operatingSystemVersion
        return "macOS \(version.majorVersion).\(version.minorVersion).\(version.patchVersion) · \(modelName) · Tellio build \(UpdateChecker.currentBuild)"
    }

    private static var modelName: String {
        var size = 0
        sysctlbyname("hw.model", nil, &size, nil, 0)
        guard size > 0 else { return "Mac" }
        var name = [CChar](repeating: 0, count: size)
        sysctlbyname("hw.model", &name, &size, nil, 0)
        return String(cString: name)
    }

    static func send(kind: Kind, message: String, contact: String, includeDevice: Bool) async throws -> Sent {
        guard let base = baseURL else {
            throw Failure(message: String(localized: "Feedback isn't available in this build."))
        }
        var body: [String: String] = ["kind": kind.rawValue, "message": message,
                                      "build": String(UpdateChecker.currentBuild)]
        if !contact.isEmpty { body["contact"] = contact }
        if includeDevice { body["device"] = deviceDetails }

        var request = URLRequest(url: base.appendingPathComponent("feedback"))
        request.httpMethod = "POST"
        request.timeoutInterval = 30
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONEncoder().encode(body)

        let data: Data
        let response: URLResponse
        do {
            (data, response) = try await URLSession.shared.data(for: request)
        } catch {
            throw Failure(message: String(localized: "Couldn't reach the feedback service. Check your connection and try again."))
        }
        let reply = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
        guard let http = response as? HTTPURLResponse, http.statusCode == 201,
              let number = reply?["number"] as? Int else {
            throw Failure(message: reply?["error"] as? String ?? String(localized: "Couldn't send it right now. Please try again later."))
        }
        return Sent(number: number)
    }
}

