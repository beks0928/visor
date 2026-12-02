import Foundation

/// Что macOS считает «Сейчас играет»: то же, что в Пункте управления. Знает песню в любом приложении и во вкладке браузера,
/// играет она или стоит на паузе, и какое приложение заиграло последним. Заголовки вкладок этого не дают:
/// Яндекс Музыка, например, держит в заголовке «собираем музыку…» и во время игры.
/// С macOS 15.4 MediaRemote отвечает только программам Apple, поэтому чтение идёт через системный /usr/bin/perl,
/// который загружает маленькую библиотеку Visor (Helpers/NowPlaying.m) и печатает одну строку JSON.
struct SystemNowPlaying: Equatable, Sendable {
    let bundleID: String?
    let title: String
    let artist: String
    let album: String
    let duration: Double?
    let elapsed: Double?
    let playing: Bool
    /// Когда записана позиция `elapsed`.
    let stamp: Date

    nonisolated static func parse(_ text: String, now: Date = Date()) -> SystemNowPlaying? {
        guard let line = text.split(separator: "\n").last(where: { $0.hasPrefix("{") }),
              let root = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
              let title = root["title"] as? String, !title.isEmpty else { return nil }
        let rate = (root["rate"] as? Double) ?? 0
        let stamp = (root["timestamp"] as? Double).map { Date(timeIntervalSince1970: $0) } ?? now
        return SystemNowPlaying(bundleID: root["bundle"] as? String, title: title, artist: root["artist"] as? String ?? "",
                                album: root["album"] as? String ?? "", duration: (root["duration"] as? Double).flatMap { $0 > 0 ? $0 : nil },
                                elapsed: root["elapsed"] as? Double, playing: rate > 0, stamp: min(stamp, now))
    }

    nonisolated static var helperPath: String? {
        Bundle.main.path(forResource: "visor-nowplaying", ofType: "dylib")
    }

    /// Не дольше 3 секунд. nil: помощника нет, macOS не ответила или ничего не играет.
    static func read() async -> SystemNowPlaying? {
        await run("visor_now_playing").flatMap { parse($0) }
    }

    /// Команда тому, что сейчас играет в macOS: play, pause, toggle, next, previous или seek:<секунды>.
    @discardableResult
    static func send(_ command: String) async -> Bool {
        await run("visor_command", environment: ["VISOR_MR_COMMAND": command])?.contains("ok") == true
    }

    private static func run(_ symbol: String, environment: [String: String] = [:]) async -> String? {
        guard let helper = helperPath else { return nil }
        let loader = #"use DynaLoader; my $l = DynaLoader::dl_load_file($ARGV[0], 0) or exit 1; my $s = DynaLoader::dl_find_symbol($l, $ARGV[1]) or exit 1; DynaLoader::dl_install_xsub("main::np", $s); np();"#
        return await Task.detached {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/perl")
            process.arguments = ["-e", loader, helper, symbol]
            process.environment = ProcessInfo.processInfo.environment.merging(environment) { $1 }
            let out = Pipe()
            process.standardOutput = out
            process.standardError = FileHandle.nullDevice
            do { try process.run() } catch { return nil }
            let deadline = Date().addingTimeInterval(3)
            while process.isRunning, Date() < deadline { usleep(20_000) }
            if process.isRunning { process.terminate(); return nil }
            return String(decoding: out.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
        }.value
    }
}
