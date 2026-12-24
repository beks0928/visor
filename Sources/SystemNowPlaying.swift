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

    /// Обложка песни `title` от самой macOS: приходит сразу и без интернета, в том числе у вкладок и своих файлов.
    /// nil: сейчас играет другая песня или приложение не дало картинку.
    static func artwork(title: String) async -> Data? {
        await run("visor_artwork").flatMap { parseArtwork($0, title: title) }
    }

    nonisolated static func parseArtwork(_ text: String, title: String) -> Data? {
        guard let line = text.split(separator: "\n").last(where: { $0.hasPrefix("{") }),
              let root = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
              let playing = root["title"] as? String, let encoded = root["artwork"] as? String,
              playing.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(title.trimmingCharacters(in: .whitespaces)) == .orderedSame
        else { return nil }
        return Data(base64Encoded: encoded).flatMap { $0.isEmpty ? nil : $0 }
    }

    /// Команда тому, что сейчас играет в macOS: play, pause, toggle, next, previous или seek:<секунды>.
    @discardableResult
    static func send(_ command: String) async -> Bool {
        // Слежение уже запущено: команда уходит в него сразу, без нового процесса.
        if await SystemWatcher.shared.send(command) { return true }
        return await run("visor_command", environment: ["VISOR_MR_COMMAND": command])?.contains("ok") == true
    }

    nonisolated static let loader = #"use DynaLoader; my $l = DynaLoader::dl_load_file($ARGV[0], 0) or exit 1; my $s = DynaLoader::dl_find_symbol($l, $ARGV[1]) or exit 1; DynaLoader::dl_install_xsub("main::np", $s); np();"#

    private static func run(_ symbol: String, environment: [String: String] = [:]) async -> String? {
        guard let helper = helperPath else { return nil }
        return await Task.detached {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/perl")
            process.arguments = ["-e", loader, helper, symbol]
            process.environment = ProcessInfo.processInfo.environment.merging(environment) { $1 }
            let out = Pipe()
            process.standardOutput = out
            process.standardError = FileHandle.nullDevice
            do { try process.run() } catch { return nil }
            // Вывод читается, пока процесс работает: обложка больше буфера канала, и помощник ждал бы, когда её заберут.
            let watchdog = DispatchWorkItem { if process.isRunning { process.terminate() } }
            DispatchQueue.global().asyncAfter(deadline: .now() + 3, execute: watchdog)
            let data = out.fileHandleForReading.readDataToEndOfFile()
            process.waitUntilExit()
            watchdog.cancel()
            return process.terminationReason == .exit ? String(decoding: data, as: UTF8.self) : nil
        }.value
    }
}

/// Постоянный процесс помощника: строка «Сейчас играет» сразу после каждой перемены, примерно через четверть секунды.
/// Так Visor узнаёт, что заиграл другой источник, без ожидания очередного опроса.
/// Если процесс завершился, он запускается заново; при выходе Visor закрывается его stdin, и он завершается сам.
@MainActor
final class SystemWatcher {
    static let shared = SystemWatcher()
    var onChange: ((SystemNowPlaying) -> Void)?
    private var process: Process?
    private var input: Pipe?

    var isRunning: Bool { process?.isRunning == true }

    func send(_ command: String) -> Bool {
        guard isRunning, let input else { return false }
        do { try input.fileHandleForWriting.write(contentsOf: Data((command + "\n").utf8)) } catch { return false }
        return true
    }

    func start() {
        guard process == nil, let helper = SystemNowPlaying.helperPath else { return }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/perl")
        process.arguments = ["-e", SystemNowPlaying.loader, helper, "visor_watch"]
        let input = Pipe(), output = Pipe()
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        let lines = LineBuffer()
        output.fileHandleForReading.readabilityHandler = { handle in
            let data = handle.availableData
            if data.isEmpty { handle.readabilityHandler = nil; return }
            for line in lines.append(data) {
                guard let value = SystemNowPlaying.parse(line) else { continue }
                Task { @MainActor in SystemWatcher.shared.onChange?(value) }
            }
        }
        process.terminationHandler = { _ in
            Task { @MainActor in
                SystemWatcher.shared.process = nil
                try? await Task.sleep(for: .seconds(3))
                SystemWatcher.shared.start()
            }
        }
        do { try process.run() } catch { return }
        self.process = process
        self.input = input
    }
}

/// Собирает куски вывода в целые строки.
private final class LineBuffer: @unchecked Sendable {
    private var data = Data()
    private let lock = NSLock()

    func append(_ chunk: Data) -> [String] {
        lock.lock(); defer { lock.unlock() }
        data.append(chunk)
        var lines: [String] = []
        while let end = data.firstIndex(of: 10) {
            lines.append(String(decoding: data[data.startIndex..<end], as: UTF8.self))
            data.removeSubrange(data.startIndex...end)
        }
        return lines
    }
}
