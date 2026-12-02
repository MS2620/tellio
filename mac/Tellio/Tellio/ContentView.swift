import SwiftUI

/// The pages in the sidebar.
enum Page {
    case home, movies, series, calendar, liveTV, sports, reminders
}

struct ContentView: View {
    @EnvironmentObject private var settings: AppSettings
    @State private var page: Page? = .home

    var body: some View {
        NavigationSplitView {
            List(selection: $page) {
                Label("Home", systemImage: "house").tag(Page.home)
                Section("Entertainment"){
                    Label("Movies", systemImage: "film").tag(Page.movies)
                    Label("Series", systemImage: "play.tv").tag(Page.series)
                    Label("Calendar", systemImage: "calendar").tag(Page.calendar)
                }
                
                Section("Live") {
                    Label("Live TV", systemImage: "dot.radiowaves.left.and.right").tag(Page.liveTV)
                    Label("Sports", systemImage: "soccerball").tag(Page.sports)
                    Label("Reminders", systemImage: "bell").tag(Page.reminders)
                }
            }
            .navigationSplitViewColumnWidth(220)
        } detail: {
            switch page {
            case .home:
                NavigationStack { HomeView() }
            default:
                Text("Not built yet").foregroundStyle(.secondary)
            }
        }
        .frame(minWidth: 900, minHeight: 600)
        .containerBackground(for: .window) {
            AppBackground().environmentObject(settings)
        }
    }
}

#Preview {
    ContentView()
        .environmentObject(AppSettings())
        .frame(width: 1200, height: 750)
        .preferredColorScheme(.dark)
}
