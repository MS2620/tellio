import SwiftUI

/// The Settings window (⌘,). Just the TMDB token for now.
struct SettingsView: View {
    @EnvironmentObject private var settings: AppSettings
    @State private var status = ""

    var body: some View {
        Form {
            Section("TMDB") {
                SecureField("API Read Access Token", text: $settings.ownTmdbToken)
                HStack {
                    Button("Check token") {
                        Task { await check() }
                    }
                    .disabled(settings.tmdbToken.isEmpty)
                    Text(status).foregroundStyle(.secondary)
                }
            }
        }
        .formStyle(.grouped)
        .frame(width: 520, height: 200)
    }

    private func check() async {
        settings.ownTmdbToken = settings.ownTmdbToken.trimmingCharacters(in: .whitespacesAndNewlines)
        status = "Checking…"
        do {
            status = try await settings.tmdb.validate() ? "Connected" : "That token was refused"
        } catch {
            status = "That didn't work. Check the token and your connection."
        }
    }
}
