import SwiftUI

@main
struct TellioApp: App {
    var body: some Scene {
        Window("Tellio", id: "main") {
            ContentView()
                .preferredColorScheme(.dark)
        }
        .defaultSize(width: 1440, height: 900)
    }
}
