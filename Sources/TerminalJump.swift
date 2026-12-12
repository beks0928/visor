import AppKit
import Darwin

/// Переход к окну агента: по процессу сессии находится программа, в которой он запущен (Terminal, iTerm2, Ghostty, Warp
/// или редактор), и она выходит вперёд. В Terminal и iTerm2 ещё и выбирается нужная вкладка: они умеют найти её по tty.
/// Ghostty и Warp этого не умеют, у них вперёд выходит само приложение.
@MainActor
enum TerminalJump {
    /// Терминалы, которые Visor знает по имени. Другая программа с окном (редактор) тоже подойдёт: она просто выйдет вперёд.
    nonisolated static let terminals: [String: String] = [
        "com.apple.Terminal": "Terminal", "com.googlecode.iterm2": "iTerm2",
        "com.mitchellh.ghostty": "Ghostty", "dev.warp.Warp-Stable": "Warp",
    ]

    struct Host: Equatable {
        let pid: Int32
        let bundleID: String
    }

    // MARK: Правила (проверяются в самопроверке)

    /// Поднимается по родителям процесса до первой программы с окном. `app` отдаёт её идентификатор, если это такая программа.
    nonisolated static func host(for pid: Int32, parent: (Int32) -> Int32?, app: (Int32) -> String?) -> Host? {
        var current = pid
        for _ in 0..<32 {
            if let bundleID = app(current) { return Host(pid: current, bundleID: bundleID) }
            guard let next = parent(current), next > 1, next != current else { return nil }
            current = next
        }
        return nil
    }

    /// Скрипт, который выбирает вкладку с этим tty. nil: программа выбирать вкладку не умеет.
    nonisolated static func script(bundleID: String, tty: String) -> String? {
        guard tty.hasPrefix("/dev/tty"), !tty.contains("\"") else { return nil }
        switch bundleID {
        case "com.apple.Terminal":
            return """
            tell application "Terminal"
                repeat with w in windows
                    repeat with t in tabs of w
                        if tty of t is "\(tty)" then
                            set selected of t to true
                            set index of w to 1
                            return "ok"
                        end if
                    end repeat
                end repeat
            end tell
            return "нет"
            """
        case "com.googlecode.iterm2":
            return """
            tell application "iTerm2"
                repeat with w in windows
                    repeat with t in tabs of w
                        repeat with s in sessions of t
                            if tty of s is "\(tty)" then
                                select w
                                tell t to select
                                tell s to select
                                return "ok"
                            end if
                        end repeat
                    end repeat
                end repeat
            end tell
            return "нет"
            """
        default:
            return nil
        }
    }

    /// Процесс агента узнаётся по имени программы или по её аргументам (Gemini CLI и Qwen Code запускаются через node).
    nonisolated static func looksLikeAgent(_ agent: AgentKind, name: String, arguments: String) -> Bool {
        let words: [String]
        switch agent {
        case .claude: words = ["claude"]
        case .codex: words = ["codex"]
        case .gemini: words = ["gemini"]
        case .qwen: words = ["qwen"]
        case .custom: return false
        }
        let text = (name + " " + arguments).lowercased()
        return words.contains { text.contains($0) }
    }

    /// Подпись кнопки: «Terminal», «iTerm2»… или просто «окно агента», когда программа ещё не найдена.
    nonisolated static func title(for bundleID: String?) -> String {
        bundleID.flatMap { terminals[$0] } ?? String(localized: "окно агента")
    }

    // MARK: Процессы

    private static func parent(of pid: Int32) -> Int32? {
        var info = proc_bsdinfo()
        let size = Int32(MemoryLayout<proc_bsdinfo>.size)
        guard proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &info, size) == size else { return nil }
        return Int32(info.pbi_ppid)
    }

    private static func tty(of pid: Int32) -> String? {
        var info = proc_bsdinfo()
        let size = Int32(MemoryLayout<proc_bsdinfo>.size)
        guard proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &info, size) == size, info.e_tdev != UInt32.max,
              let name = devname(dev_t(info.e_tdev), S_IFCHR) else { return nil }
        return "/dev/" + String(cString: name)
    }

    private static func name(of pid: Int32) -> String {
        var buffer = [CChar](repeating: 0, count: 4096)
        guard proc_pidpath(pid, &buffer, UInt32(buffer.count)) > 0 else { return "" }
        return (String(cString: buffer) as NSString).lastPathComponent
    }

    private static func cwd(of pid: Int32) -> String? {
        var info = proc_vnodepathinfo()
        let size = Int32(MemoryLayout<proc_vnodepathinfo>.size)
        guard proc_pidinfo(pid, PROC_PIDVNODEPATHINFO, 0, &info, size) == size else { return nil }
        return withUnsafePointer(to: &info.pvi_cdir.vip_path) {
            $0.withMemoryRebound(to: CChar.self, capacity: Int(MAXPATHLEN)) { String(cString: $0) }
        }
    }

    /// Аргументы запуска процесса одной строкой (sysctl KERN_PROCARGS2). Пусто, если система их не отдаёт.
    private static func arguments(of pid: Int32) -> String {
        var mib: [Int32] = [CTL_KERN, KERN_PROCARGS2, pid]
        var size = 0
        guard sysctl(&mib, 3, nil, &size, nil, 0) == 0, size > 0 else { return "" }
        var buffer = [UInt8](repeating: 0, count: size)
        guard sysctl(&mib, 3, &buffer, &size, nil, 0) == 0 else { return "" }
        // Первые 4 байта — число аргументов, дальше строки через нули. Хватает начала: путь программы и первые аргументы.
        let text = buffer.dropFirst(4).prefix(2048).split(separator: 0).prefix(6).compactMap { String(bytes: $0, encoding: .utf8) }
        return text.joined(separator: " ")
    }

    private static func allPIDs() -> [Int32] {
        let count = proc_listallpids(nil, 0)
        guard count > 0 else { return [] }
        var pids = [Int32](repeating: 0, count: Int(count) + 64)
        let filled = proc_listallpids(&pids, Int32(pids.count * MemoryLayout<Int32>.size))
        return Array(pids.prefix(Int(max(0, filled)))).filter { $0 > 1 }
    }

    /// Процесс агента этой сессии. У Claude Code он записан в файле сессии, у остальных ищется по папке и имени программы.
    static func agentPID(for session: AgentSession) -> Int32? {
        if session.agent == .claude,
           let entry = ClaudeSessionFiles.scan().first(where: { session.id == "claude:\($0.sessionID)" }) {
            return Int32(entry.pid)
        }
        guard !session.cwd.isEmpty else { return nil }
        return allPIDs().last { pid in
            cwd(of: pid) == session.cwd && tty(of: pid) != nil
                && looksLikeAgent(session.agent, name: name(of: pid), arguments: arguments(of: pid))
        }
    }

    static func host(for session: AgentSession) -> (host: Host, tty: String?)? {
        guard let pid = agentPID(for: session) else { return nil }
        let found = host(for: pid, parent: parent(of:)) { candidate in
            guard let app = NSRunningApplication(processIdentifier: candidate), app.activationPolicy == .regular else { return nil }
            return app.bundleIdentifier
        }
        return found.map { ($0, tty(of: pid)) }
    }

    // MARK: Действие

    /// Выводит вперёд окно агента. false: процесс или его программа не нашлись (сессия закрыта, агент в tmux или по ssh).
    @discardableResult
    static func focus(_ session: AgentSession) async -> Bool {
        guard let (host, tty) = host(for: session), let app = NSRunningApplication(processIdentifier: host.pid) else { return false }
        if let tty, let source = script(bundleID: host.bundleID, tty: tty) {
            // Первый раз macOS спросит разрешение управлять терминалом: без него вперёд выйдет приложение, но не вкладка.
            _ = await Shell.osascript(source)
        }
        app.activate(options: [.activateAllWindows])
        return true
    }
}
