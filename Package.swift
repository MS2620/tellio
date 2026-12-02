// swift-tools-version: 6.0

import PackageDescription

/// Tellio for iPhone and iPad. The package sits at the repository root so it can use the
/// Apple TV app's shared code (Sources/Core, Sources/Services, Shared) directly; everything
/// iPhone-only lives in ios/. Build it from here with `ios/Scripts/run.sh` or `xtool dev`.
/// The Apple TV app (project.yml / Tellio.xcodeproj) and the Windows app (windows/) ignore it.
let ios = "ios"

let package = Package(
    name: "Tellio",
    platforms: [
        // Liquid Glass needs iOS 26.
        .iOS("26.0"),
    ],
    products: [
        // xtool builds the app from the package's single library product.
        .library(name: "Tellio", targets: ["Tellio"]),
    ],
    dependencies: [
        .package(url: "https://github.com/getsentry/sentry-cocoa", from: "9.0.0"),
        // The Apple TV app's player engine (FFmpeg-based: MKV, HEVC, surround audio).
        .package(url: "https://github.com/superuser404notfound/AetherEngine", from: "7.66.1"),
    ],
    targets: [
        .target(
            name: "Tellio",
            dependencies: [
                // The dynamic build: xtool embeds and signs it properly (the static one fails to sign).
                .product(name: "Sentry-Dynamic", package: "sentry-cocoa"),
                .product(name: "AetherEngine", package: "AetherEngine"),
            ],
            path: ".",
            exclude: [
                // Apple TV home-screen only; ios/Shims/TopShelfPublisher.swift stands in for it.
                "Sources/Core/TopShelfPublisher.swift",
                // Apple TV-only parts of the repo. SwiftPM scans the whole target folder for
                // resources, so these would otherwise be picked up (e.g. the tvOS icon catalog).
                // Resources/Licenses is kept: Settings › About › Acknowledgements shows them.
                "Resources/Assets.xcassets",
                // Translations go into the app itself (see ios/Scripts/localize.py), where
                // String(localized:) looks for them, not into this package's resource bundle.
                "Resources/Localizable.xcstrings",
                "Resources/en.lproj",
                "Resources/es.lproj",
                "Resources/de.lproj",
                "Resources/fr.lproj",
                "Resources/pt-PT.lproj",
                "Resources/pl.lproj",
                "Sources/Player",
                "Sources/Views",
                "Sources/TellioApp.swift",
                "TopShelf",
                "Tests",
                "Scripts",
                "server",
                "windows",
                "mac",
                "project.yml",
                "codemagic.yaml",
                "ExportOptions.plist",
                "README.md",
                "CONTRIBUTING.md",
                "LICENSE",
                // iPhone parts that aren't code: docs, scripts, the Info.plist and the app icon
                // (xtool adds those two to the app itself) and the iOS string catalog.
                "\(ios)/Config",
                "\(ios)/Resources",
                "\(ios)/Scripts",
                "\(ios)/README.md",
                "\(ios)/CONTRIBUTING.md",
                // Build output: the last built app holds the engine's resource files, which
                // would otherwise be read back in as this target's resources.
                "xtool",
            ],
            sources: [
                "Sources/Core",
                "Sources/Services",
                "Shared",
                "\(ios)/Shims",
                "\(ios)/Sources/App",
            ],
            resources: [
                .copy("Resources/Licenses"),
            ],
            swiftSettings: [
                // Same language mode as the Apple TV app.
                .swiftLanguageMode(.v5),
            ]
        ),
    ]
)
