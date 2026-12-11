import AppKit
import Foundation
import Observation

/// Проверка новой версии: раз в сутки спрашивает последний релиз на GitHub. Само ничего не скачивает:
/// один раз на версию показывает таблетку «Вышла версия X», а в «Настройки → Основные» кнопку «Обновить».
/// Кнопка запускает тот же установщик, что и команда из README (`scripts/install.sh`): он проверяет контрольную сумму,
/// закрывает Visor, ставит новую версию в «Программы» и открывает её.
@MainActor @Observable
final class UpdateChecker {
    static let shared = UpdateChecker()
    static let repository = "beks0928/visor"
    /// Файл релиза для Mac: без него релиз не предлагается (например, если в нём только Windows-версия).
    static let asset = "Visor.zip"
    static let interval: TimeInterval = 24 * 3600

    private(set) var latest: String?
    private(set) var pageURL: URL?
    private(set) var checking = false
    private(set) var installing = false
    private(set) var error: String?
    private(set) var checkedAt: Date?

    @ObservationIgnored private var timer: Timer?
    @ObservationIgnored private let defaults = UserDefaults.standard

    var current: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0" }
    var available: Bool { latest.map { Self.isNewer($0, than: current) } ?? false }

    private init() {
        checkedAt = defaults.object(forKey: "updates.checkedAt") as? Date
        latest = defaults.string(forKey: "updates.latest")
    }

    // MARK: Разбор

    /// Ответ `GET /repos/…/releases/latest`. Черновики и предварительные выпуски не предлагаются.
    nonisolated static func parse(_ data: Data, asset: String) -> (version: String, page: URL?)? {
        guard let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let tag = object["tag_name"] as? String,
              object["draft"] as? Bool != true, object["prerelease"] as? Bool != true else { return nil }
        let names = (object["assets"] as? [[String: Any]] ?? []).compactMap { $0["name"] as? String }
        guard names.contains(asset) else { return nil }
        return (version(tag), (object["html_url"] as? String).flatMap(URL.init(string:)))
    }

    /// «v0.1.12» → «0.1.12».
    nonisolated static func version(_ tag: String) -> String {
        tag.trimmingCharacters(in: .whitespaces).trimmingCharacters(in: CharacterSet(charactersIn: "vV"))
    }

    /// Сравнение по числам: 0.1.10 новее 0.1.9.
    nonisolated static func isNewer(_ candidate: String, than installed: String) -> Bool {
        func parts(_ text: String) -> [Int] { version(text).split(separator: ".").map { Int($0.prefix { $0.isNumber }) ?? 0 } }
        let a = parts(candidate), b = parts(installed)
        for index in 0..<max(a.count, b.count) {
            let x = index < a.count ? a[index] : 0, y = index < b.count ? b[index] : 0
            if x != y { return x > y }
        }
        return false
    }

    // MARK: Проверка

    /// Первая проверка через минуту после запуска, дальше раз в час смотрим, не прошли ли сутки.
    func start() {
        guard !CommandLine.arguments.contains("--snapshot") else { return }
        Task {
            try? await Task.sleep(for: .seconds(60))
            await checkIfDue()
        }
        timer = Timer.scheduledTimer(withTimeInterval: 3600, repeats: true) { _ in
            Task { @MainActor in await UpdateChecker.shared.checkIfDue() }
        }
    }

    func checkIfDue() async {
        if let checkedAt, Date().timeIntervalSince(checkedAt) < Self.interval { return }
        await check()
    }

    func check() async {
        guard !checking else { return }
        checking = true
        defer { checking = false }
        guard let url = URL(string: "https://api.github.com/repos/\(Self.repository)/releases/latest") else { return }
        var request = URLRequest(url: url, timeoutInterval: 15)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue("Visor", forHTTPHeaderField: "User-Agent")
        guard let (data, response) = try? await URLSession.shared.data(for: request),
              let status = (response as? HTTPURLResponse)?.statusCode else {
            error = "Нет связи с GitHub, проверю позже."
            return
        }
        checkedAt = Date()
        defaults.set(checkedAt, forKey: "updates.checkedAt")
        // 404: опубликованных релизов нет (есть только черновик).
        guard status == 200, let found = Self.parse(data, asset: Self.asset) else {
            error = status == 200 || status == 404 ? nil : "GitHub ответил \(status)."
            return
        }
        error = nil
        latest = found.version
        pageURL = found.page
        defaults.set(found.version, forKey: "updates.latest")
        // Таблетка один раз на каждую новую версию, без напоминаний каждый день.
        if available, defaults.string(forKey: "updates.announced") != found.version {
            defaults.set(found.version, forKey: "updates.announced")
            AlertCenter.shared.flash(CapsuleAlert(kind: .update, text: "Вышла версия \(found.version)", symbol: "arrow.down.circle.fill",
                                                  state: .done, blink: false), seconds: 12)
        }
    }

    // MARK: Установка

    /// Тот же установщик, что в README. Он работает отдельно от Visor: закрывает его, ставит новую версию и открывает.
    func install() {
        guard !installing else { return }
        installing = true
        let script = "https://raw.githubusercontent.com/\(Self.repository)/main/scripts/install.sh"
        let log = FileManager.default.temporaryDirectory.appendingPathComponent("visor-update.log").path
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/bash")
        process.arguments = ["-c", "nohup /bin/bash -c 'curl -fsSL \"\(script)\" | bash' > \"\(log)\" 2>&1 &"]
        do {
            try process.run()
        } catch {
            installing = false
            self.error = "Не удалось запустить обновление. Выполните команду из README в Терминале."
        }
    }
}
