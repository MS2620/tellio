import SwiftUI

@main
struct TellioApp: App {
    @StateObject private var settings = AppSettings()

    var body: some Scene {
        Window("Tellio", id: "main") {
            ContentView()
                .environmentObject(settings)
                .preferredColorScheme(.dark)
        }
        .defaultSize(width: 1440, height: 900)
        
        Settings {
            SettingsView()
                .environmentObject(settings)
                .preferredColorScheme(.dark)
        }
    }
}
