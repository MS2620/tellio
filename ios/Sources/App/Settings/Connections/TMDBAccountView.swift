import SwiftUI

/// Settings › Connections › TMDB: the catalogue and artwork token, language and region, and
/// rated artwork from RPDB.
struct TMDBAccountView: View {
    @EnvironmentObject private var settings: AppSettings
    @State private var state: ConnectionState = .checking("Checking…")
    @State private var token = ""
    @State private var rpdbKey = ""
    @State private var confirmingRemove = false

    var body: some View {
        SettingsPage("TMDB") {
            ConnectionHeader(icon: "film", state: state)

            SettingsGroup("Your token") {
                SettingsFieldRow(title: "API Read Access Token", icon: "key",
                                 prompt: settings.usingBuiltInTMDB ? "Using the built-in key" : "API Read Access Token",
                                 secure: true, text: $token)
                    .onSubmit(saveToken)
                if token != settings.ownTmdbToken {
                    Button(action: saveToken) {
                        SettingsRowLabel(title: "Save token", icon: "checkmark")
                    }
                    .buttonStyle(.plain)
                }
            }
            SettingsNote(!AppSettings.builtInTMDBToken.isEmpty
                ? "Tellio has a TMDB key built in, so there's nothing to set up. To use your own instead, get the long \"API Read Access Token\" from themoviedb.org › Settings › API."
                : "Free from themoviedb.org › Settings › API. Use the long \"API Read Access Token\", not the short API key.")

            SettingsGroup("Catalogue") {
                SettingsOptionRow(title: "Language", icon: "globe", selection: $settings.prefs.catalogueLanguage,
                                  options: LanguageOptions.catalogue)
                SettingsPickerRow(title: "Region", icon: "mappin.and.ellipse", selection: $settings.prefs.tmdbRegion,
                                  options: LanguageOptions.regions)
            }

            SettingsGroup("Rated artwork") {
                SettingsFieldRow(title: "RPDB API key", icon: "star.square", prompt: "Not set",
                                 secure: true, text: $rpdbKey)
                    .onSubmit(saveRPDBKey)
                if rpdbKey != settings.rpdbKey {
                    Button(action: saveRPDBKey) {
                        SettingsRowLabel(title: "Save key", icon: "checkmark")
                    }
                    .buttonStyle(.plain)
                }
                SettingsToggleRow(title: "Rated posters", icon: "rectangle.portrait", isOn: $settings.prefs.ratedPosters)
                    .disabled(settings.rpdbKey.isEmpty)
                SettingsToggleRow(title: "Rated backdrops", icon: "rectangle", isOn: $settings.prefs.ratedBackdrops)
                    .disabled(settings.rpdbKey.isEmpty)
                SettingsToggleRow(title: "Rated art on title pages", icon: "info.circle", isOn: $settings.prefs.ratedOnTitlePages)
                    .disabled(settings.rpdbKey.isEmpty)
            }
            SettingsNote("Posters and backdrops with ratings on them, from ratingposterdb.com with your own API key. TMDB still provides search, title details and any image RPDB doesn't have. Smaller RPDB plans only include posters, so rated backdrops start off. Title pages keep TMDB's artwork unless you turn on rated art there too.")

            SettingsGroup {
                Button {
                    Task { await check() }
                } label: {
                    SettingsRowLabel(title: "Test connection", icon: "arrow.clockwise")
                }
                .buttonStyle(.plain)
                .disabled(settings.tmdbToken.isEmpty)
                if !settings.ownTmdbToken.isEmpty {
                    DestructiveRow(title: AppSettings.builtInTMDBToken.isEmpty ? "Remove token" : "Remove your token",
                                   icon: "trash") { confirmingRemove = true }
                }
            }
        }
        .onAppear {
            token = settings.ownTmdbToken
            rpdbKey = settings.rpdbKey
        }
        .task(id: settings.tmdbToken) { await check() }
        .confirmationDialog("Remove the TMDB token?", isPresented: $confirmingRemove, titleVisibility: .visible) {
            Button("Remove token", role: .destructive) {
                settings.tmdbToken = ""
                token = ""
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text(AppSettings.builtInTMDBToken.isEmpty
                 ? "Home, Browse and Search need it to show anything."
                 : "Tellio goes back to its built-in key.")
        }
    }

    private func saveToken() {
        settings.tmdbToken = token.trimmingCharacters(in: .whitespacesAndNewlines)
        token = settings.ownTmdbToken
    }

    private func saveRPDBKey() {
        settings.rpdbKey = rpdbKey.trimmingCharacters(in: .whitespacesAndNewlines)
        rpdbKey = settings.rpdbKey
    }

    private func check() async {
        state = .checking("Checking…")
        state = await ConnectionCheck.tmdb(settings)
    }
}
