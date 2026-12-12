import AppKit
import Foundation
import Observation

/// Проверка новой версии: при каждом запуске Visor и потом раз в сутки спрашивает последний релиз на GitHub.
/// Без спроса ничего не скачивает: если вышла версия новее, остров раскрывается с вопросом «Обновить?».
/// «Обновить» запускает тот же установщик, что и команда из README (`scripts/install.sh`): он проверяет контрольную сумму,
/// закрывает Visor, ставит новую версию в «Программы» и открывает её. «Позже» откладывает вопрос до следующего запуска.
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
    /// «Позже»: до следующего запуска Visor про эту версию не спрашивает.
    private(set) var postponed = false
    /// О какой версии уже сообщили в этом запуске: суточная перепроверка не раскрывает остров повторно.
    @ObservationIgnored private var announced: String?

    @ObservationIgnored private var timer: Timer?
    @ObservationIgnored private let defaults = UserDefaults.standard

    var current: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0" }
    var available: Bool { latest.map { Self.isNewer($0, than: current) } ?? false }
    /// Показывать ли вопрос «Вышла версия X. Обновить?» в острове.
    var promptVisible: Bool { installing || Self.shouldPrompt(latest: latest, current: current, postponed: postponed) }

    nonisolated static func shouldPrompt(latest: String?, current: String, postponed: Bool) -> Bool {
        guard let latest, !postponed else { return false }
        return isNewer(latest, than: current)
    }

    func postpone() {
        postponed = true
        IslandController.shared.updatePromptChanged()
    }

    private init() {
        checkedAt = defaults.object(forKey: "updates.checkedAt") as? Date
        latest = defaults.string(forKey: "updates.latest")
    }

    /// Для снимков в самопроверке: как выглядит вопрос, когда вышла версия `latest`.
    init(previewLatest latest: String) {
        self.latest = latest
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

    /// Проверка при каждом запуске (через 5 секунд, когда остров уже на месте), дальше раз в час смотрим, не прошли ли сутки.
    func start() {
        guard !CommandLine.arguments.contains("--snapshot") else { return }
        Task {
            try? await Task.sleep(for: .seconds(5))
            await check(atLaunch: true)
        }
        timer = Timer.scheduledTimer(withTimeInterval: 3600, repeats: true) { _ in
            Task { @MainActor in await UpdateChecker.shared.checkIfDue() }
        }
    }

    func checkIfDue() async {
        if let checkedAt, Date().timeIntervalSince(checkedAt) < Self.interval { return }
        await check()
    }

    /// `atLaunch`: проверка при запуске Visor. Найдя новую версию, она раскрывает остров с вопросом.
    func check(atLaunch: Bool = false) async {
        guard !checking else { return }
        checking = true
        defer { checking = false }
        // VISOR_UPDATE_API подменяет ответ GitHub локальным файлом (file://…) только для проверки; установщик от него не зависит.
        let override = ProcessInfo.processInfo.environment["VISOR_UPDATE_API"].flatMap(URL.init(string:))
        let data: Data, status: Int
        if let override, override.isFileURL, let local = try? Data(contentsOf: override) {
            (data, status) = (local, 200)
        } else {
            guard let url = URL(string: "https://api.github.com/repos/\(Self.repository)/releases/latest") else { return }
            var request = URLRequest(url: url, timeoutInterval: 15)
            request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
            request.setValue("Visor", forHTTPHeaderField: "User-Agent")
            guard let (body, response) = try? await URLSession.shared.data(for: request),
                  let code = (response as? HTTPURLResponse)?.statusCode else {
                error = String(localized: "Нет связи с GitHub, проверю позже.")
                return
            }
            (data, status) = (body, code)
        }
        checkedAt = Date()
        defaults.set(checkedAt, forKey: "updates.checkedAt")
        // 404: опубликованных релизов нет (есть только черновик).
        guard status == 200, let found = Self.parse(data, asset: Self.asset) else {
            error = status == 200 || status == 404 ? nil : String(localized: "GitHub ответил \(status).")
            return
        }
        error = nil
        latest = found.version
        pageURL = found.page
        defaults.set(found.version, forKey: "updates.latest")
        IslandController.shared.updatePromptChanged()
        // Сообщение один раз за запуск на каждую версию: таблетка на полминуты, а при запуске ещё и раскрытый остров с вопросом.
        if promptVisible, announced != found.version {
            announced = found.version
            AlertCenter.shared.flash(CapsuleAlert(kind: .update, text: String(localized: "Вышла версия \(found.version)"), symbol: "arrow.down.circle.fill",
                                                  state: .done, blink: false), seconds: 30)
            if atLaunch { IslandController.shared.showUpdatePrompt() }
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
            self.error = String(localized: "Не удалось запустить обновление. Выполните команду из README в Терминале.")
            return
        }
        // Установщик сам закрывает Visor. Если через три минуты Visor ещё жив, обновление не прошло (нет сети, сумма не сошлась).
        Task {
            try? await Task.sleep(for: .seconds(180))
            guard installing else { return }
            installing = false
            let tail = (try? String(contentsOfFile: log, encoding: .utf8))?.split(separator: "\n").last.map(String.init) ?? ""
            self.error = String(localized: "Обновление не завершилось. \(tail)").trimmingCharacters(in: .whitespaces)
            IslandController.shared.updatePromptChanged()
        }
    }
}
