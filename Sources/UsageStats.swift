import Foundation
import SwiftUI

/// Расход по дням: токены и примерная цена за сегодня и неделю, по агентам и сессиям.
/// Берётся из локальных журналов: Claude Code пишет `~/.claude/projects/*/<сессия>.jsonl` с полем `usage` у каждого ответа,
/// Codex — `~/.codex/sessions/**/rollout-*.jsonl` с событиями `token_count`.
/// Цена считается только для Claude по тарифам Anthropic (справка от 3 ноября 2026) и показывается как примерная:
/// подписка Claude не списывает деньги за токены, это стоимость того же объёма по тарифу API.
struct UsageEntry: Equatable, Sendable {
    let date: Date
    let agent: AgentKind
    let session: String
    let project: String
    let model: String
    let input: Int
    let output: Int
    let cacheWrite: Int
    let cacheRead: Int
    /// Сколько из записи кеша живёт час (дороже пятиминутной).
    let cacheWriteHour: Int

    var tokens: Int { input + output + cacheWrite + cacheRead }
}

struct UsageSummary: Equatable, Sendable {
    struct Line: Equatable, Sendable {
        let title: String
        let tokens: Int
        /// nil: цену посчитать нечем (модели Codex).
        let cost: Double?
    }

    var today = Line(title: "", tokens: 0, cost: 0)
    var week = Line(title: "", tokens: 0, cost: 0)
    var agents: [Line] = []
    var sessions: [Line] = []
}

enum UsageStats {
    /// Доллары за миллион токенов: вход, выход, чтение кеша.
    nonisolated static let prices: [(prefix: String, input: Double, output: Double, cacheRead: Double)] = [
        ("claude-fable-5-2", 8, 40, 0.20), ("claude-mythos-5-2", 8, 40, 0.20),
        ("claude-fable-5", 10, 50, 1.0), ("claude-mythos-5", 10, 50, 1.0),
        ("claude-opus-5-5", 4, 20, 0.20), ("claude-opus", 5, 25, 0.50),
        ("claude-sonnet-5-5", 2, 10, 0.10), ("claude-sonnet-5", 2, 10, 0.20), ("claude-sonnet", 3, 15, 0.30),
        ("claude-haiku-5-5", 0.10, 0.50, 0.01), ("claude-haiku", 1, 5, 0.10),
    ]

    /// Цена записи в долларах. Запись кеша на 5 минут стоит 1,25 входа, на час — 2 входа. nil: модель не Claude.
    nonisolated static func cost(of entry: UsageEntry) -> Double? {
        guard let price = prices.first(where: { entry.model.hasPrefix($0.prefix) }) else { return nil }
        let hour = Double(entry.cacheWriteHour), fiveMinutes = Double(max(0, entry.cacheWrite - entry.cacheWriteHour))
        let dollars = Double(entry.input) * price.input + Double(entry.output) * price.output
            + fiveMinutes * price.input * 1.25 + hour * price.input * 2 + Double(entry.cacheRead) * price.cacheRead
        return dollars / 1_000_000
    }

    // ISO8601DateFormatter можно вызывать из разных потоков; создавать его на каждую строку журнала дорого.
    nonisolated(unsafe) private static let precise: ISO8601DateFormatter = {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter
    }()
    nonisolated(unsafe) private static let plain = ISO8601DateFormatter()

    nonisolated static func date(_ text: String) -> Date? {
        precise.date(from: text) ?? plain.date(from: text)
    }

    /// Одна строка журнала Claude Code. Ответ модели записывается несколькими строками с одним `message.id`:
    /// `id` возвращается, чтобы считать каждый ответ один раз.
    nonisolated static func claudeLine(_ line: Substring, session: String) -> (id: String, entry: UsageEntry)? {
        guard line.contains("\"usage\""),
              let object = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any],
              let message = object["message"] as? [String: Any], let usage = message["usage"] as? [String: Any],
              let stamp = (object["timestamp"] as? String).flatMap(date) else { return nil }
        let id = (message["id"] as? String) ?? (object["requestId"] as? String) ?? UUID().uuidString
        let creation = usage["cache_creation"] as? [String: Any]
        let entry = UsageEntry(date: stamp, agent: .claude, session: session,
                               project: ((object["cwd"] as? String ?? "") as NSString).lastPathComponent,
                               model: message["model"] as? String ?? "", input: usage["input_tokens"] as? Int ?? 0,
                               output: usage["output_tokens"] as? Int ?? 0, cacheWrite: usage["cache_creation_input_tokens"] as? Int ?? 0,
                               cacheRead: usage["cache_read_input_tokens"] as? Int ?? 0,
                               cacheWriteHour: creation?["ephemeral_1h_input_tokens"] as? Int ?? 0)
        return (id, entry)
    }

    /// Журнал Codex: модель из `turn_context`, расход каждого ответа из `token_count` (`last_token_usage`).
    nonisolated static func codexLines(_ text: String, session: String) -> [UsageEntry] {
        var scan = CodexScan()
        return text.split(separator: "\n").compactMap { scan.add(Data($0.utf8), session: session) }
    }

    /// Модель и папка объявляются отдельными строками раньше расхода, поэтому разбор помнит последние.
    struct CodexScan: Sendable {
        private var model = "", project = ""

        mutating func add(_ line: Data, session: String) -> UsageEntry? {
            guard let object = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any],
                  let payload = object["payload"] as? [String: Any] else { return nil }
            if let name = payload["model"] as? String { model = name }
            if let cwd = payload["cwd"] as? String { project = (cwd as NSString).lastPathComponent }
            guard payload["type"] as? String == "token_count", let stamp = (object["timestamp"] as? String).flatMap(UsageStats.date),
                  let last = (payload["info"] as? [String: Any])?["last_token_usage"] as? [String: Any] else { return nil }
            let cached = last["cached_input_tokens"] as? Int ?? 0
            return UsageEntry(date: stamp, agent: .codex, session: session, project: project, model: model,
                              input: max(0, (last["input_tokens"] as? Int ?? 0) - cached), output: last["output_tokens"] as? Int ?? 0,
                              cacheWrite: 0, cacheRead: cached, cacheWriteHour: 0)
        }
    }

    /// Итоги: сегодня, последние 7 дней, по агентам и по сессиям (сессии — 3 самые расходные за неделю).
    nonisolated static func summarize(_ entries: [UsageEntry], now: Date, calendar: Calendar = .current, russian: Bool = L10n.russian) -> UsageSummary {
        let dayStart = calendar.startOfDay(for: now)
        let weekStart = calendar.date(byAdding: .day, value: -6, to: dayStart) ?? dayStart
        func line(_ title: String, _ items: [UsageEntry]) -> UsageSummary.Line {
            let costs = items.map(cost(of:))
            let known = costs.compactMap { $0 }
            return .init(title: title, tokens: items.reduce(0) { $0 + $1.tokens }, cost: known.isEmpty && !items.isEmpty ? nil : known.reduce(0, +))
        }
        let week = entries.filter { $0.date >= weekStart && $0.date <= now }
        var summary = UsageSummary()
        summary.today = line(russian ? "Сегодня" : "Today", week.filter { $0.date >= dayStart })
        summary.week = line(russian ? "7 дней" : "7 days", week)
        summary.agents = Dictionary(grouping: week, by: \.agent).map { line($0.key.name, $0.value) }.sorted { $0.tokens > $1.tokens }
        summary.sessions = Dictionary(grouping: week, by: \.session).map { _, items in
            line(items.last?.project.isEmpty == false ? items.last!.project : (russian ? "сессия" : "session"), items)
        }.sorted { ($0.cost ?? 0, $0.tokens) > ($1.cost ?? 0, $1.tokens) }.prefix(3).map { $0 }
        return summary
    }

    /// «1,2 млн», «340 тыс.» / «1.2M», «340K».
    nonisolated static func tokensText(_ count: Int, russian: Bool = L10n.russian) -> String {
        let value = Double(count)
        let (number, unit): (Double, String) = value >= 1_000_000 ? (value / 1_000_000, russian ? " млн" : "M")
            : value >= 1_000 ? (value / 1_000, russian ? " тыс." : "K") : (value, "")
        let digits = number >= 100 || unit.isEmpty ? "%.0f" : "%.1f"
        var text = String(format: digits, number)
        if russian { text = text.replacingOccurrences(of: ".", with: ",") }
        return text + unit
    }

    nonisolated static func costText(_ cost: Double?) -> String {
        guard let cost else { return "—" }
        return cost < 0.01 && cost > 0 ? "≈ <$0.01" : String(format: "≈ $%.2f", cost)
    }

    /// Читает журналы за последние 8 дней. Старые файлы пропускаются по дате изменения.
    /// Повторный вызов дочитывает только то, что появилось с прошлого раза.
    nonisolated static func load(now: Date = Date()) -> [UsageEntry] { UsageJournal.shared.load(now: now) }
}

/// Разобранные журналы между открытиями карточки: записи расхода и место, до которого файл прочитан.
final class UsageJournal: @unchecked Sendable {
    static let shared = UsageJournal()

    private struct File {
        var offset: UInt64 = 0
        var codex = UsageStats.CodexScan()
        var entries: [(id: String?, entry: UsageEntry)] = []
    }

    private let lock = NSLock()
    private var files: [String: File] = [:]
    private static let usage = Array("\"usage\"".utf8)
    private static let codexMarkers = ["\"token_count\"", "\"model\"", "\"cwd\""].map { Array($0.utf8) }

    nonisolated func load(now: Date) -> [UsageEntry] {
        lock.lock()
        defer { lock.unlock() }
        let home = FileManager.default.homeDirectoryForCurrentUser
        let cutoff = now.addingTimeInterval(-8 * 86400)
        let claude = Self.recent(in: home.appendingPathComponent(".claude/projects"), since: cutoff)
        let codex = Self.recent(in: home.appendingPathComponent(".codex/sessions"), since: cutoff)
        let fresh = Set((claude + codex).map(\.path))
        files = files.filter { fresh.contains($0.key) }

        var result: [UsageEntry] = []
        var seen = Set<String>()
        for (url, isCodex) in claude.map({ ($0, false) }) + codex.map({ ($0, true) }) {
            for item in update(url, codex: isCodex, cutoff: cutoff) where item.entry.date >= cutoff {
                if let id = item.id, !seen.insert(id).inserted { continue }
                result.append(item.entry)
            }
        }
        return result
    }

    private nonisolated func update(_ url: URL, codex: Bool, cutoff: Date) -> [(id: String?, entry: UsageEntry)] {
        let path = url.path, session = url.deletingPathExtension().lastPathComponent
        var file = files[path] ?? File()
        if JournalReader.size(of: path) < file.offset { file = File() } // журнал переписан заново
        let end = JournalReader.lines(of: path, from: file.offset) { line in
            if codex {
                guard Self.codexMarkers.contains(where: { JournalReader.contains(line, $0) }),
                      let entry = file.codex.add(Data(line), session: session), entry.date >= cutoff else { return }
                file.entries.append((nil, entry))
            } else {
                guard JournalReader.contains(line, Self.usage),
                      let parsed = UsageStats.claudeLine(Substring(String(decoding: line, as: UTF8.self)), session: session),
                      parsed.entry.date >= cutoff, file.entries.last?.id != parsed.id else { return }
                file.entries.append((parsed.id, parsed.entry))
            }
        }
        if let end { file.offset = end }
        file.entries.removeAll { $0.entry.date < cutoff }
        files[path] = file
        return file.entries
    }

    private nonisolated static func recent(in folder: URL, since cutoff: Date) -> [URL] {
        guard let walker = FileManager.default.enumerator(at: folder, includingPropertiesForKeys: [.contentModificationDateKey]) else { return [] }
        return walker.compactMap { $0 as? URL }.filter { url in
            url.pathExtension == "jsonl"
                && ((try? url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate ?? .distantPast) >= cutoff
        }
    }
}

/// Карточка «Расход» во вкладке «Агенты»: журналы читаются при открытии вкладки и по кнопке.
@MainActor @Observable
final class UsageStore {
    static let shared = UsageStore()
    private(set) var summary: UsageSummary?
    private(set) var loading = false

    func refresh() {
        guard !loading else { return }
        loading = true
        Task {
            let entries = await Task.detached(priority: .utility) { UsageStats.load() }.value
            summary = UsageStats.summarize(entries, now: Date())
            loading = false
        }
    }
}

struct UsageCard: View {
    var store: UsageStore = .shared

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text("Расход").font(.system(size: 12, weight: .semibold))
                Spacer()
                Button { store.refresh() } label: {
                    Image(systemName: "arrow.clockwise").font(.system(size: 10.5, weight: .medium)).foregroundStyle(Palette.muted)
                }
                .buttonStyle(.plain)
                .disabled(store.loading)
                .hint(String(localized: "Обновить расход"), String(localized: "Перечитать журналы Claude Code и Codex на этом Mac."))
            }
            if let summary = store.summary {
                row(summary.today, bold: true)
                row(summary.week, bold: true)
                if !summary.agents.isEmpty {
                    Divider().overlay(Palette.hairline)
                    ForEach(summary.agents, id: \.title) { row($0) }
                }
                if !summary.sessions.isEmpty {
                    Divider().overlay(Palette.hairline)
                    ForEach(Array(summary.sessions.enumerated()), id: \.offset) { row($0.element) }
                }
                Text("Цена примерная, по тарифам API Anthropic. Для Codex только токены.")
                    .font(.system(size: 10)).foregroundStyle(Palette.muted).fixedSize(horizontal: false, vertical: true)
            } else {
                Text(store.loading ? String(localized: "Читаю журналы…") : String(localized: "Нет данных")).font(.system(size: 11)).foregroundStyle(Palette.muted)
            }
        }
        .padding(10)
        .background(RoundedRectangle(cornerRadius: 12).fill(Palette.card))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(Palette.cardBorder))
        .onAppear { if store.summary == nil { store.refresh() } }
    }

    private func row(_ line: UsageSummary.Line, bold: Bool = false) -> some View {
        HStack(spacing: 6) {
            Text(line.title).font(.system(size: 11, weight: bold ? .medium : .regular)).lineLimit(1)
            Spacer(minLength: 4)
            Text(UsageStats.tokensText(line.tokens)).font(.system(size: 10.5).monospacedDigit()).foregroundStyle(Palette.muted)
            Text(UsageStats.costText(line.cost)).font(.system(size: 11, weight: bold ? .medium : .regular).monospacedDigit())
        }
    }
}
