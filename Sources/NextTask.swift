import AppKit
import SwiftUI

/// Следующее задание агенту: пока он занят, задание пишется в острове, а когда агент закончит, Visor впечатывает его
/// во вкладку Terminal или iTerm2 этой сессии и нажимает Enter. Вкладка находится по tty процесса агента.
/// Ghostty, Warp и редакторы ввод текста снаружи не принимают: там задание остаётся в острове.
enum NextTask {
    nonisolated static let supported: Set<String> = ["com.apple.Terminal", "com.googlecode.iterm2"]

    /// Одна строка: перевод строки отправил бы задание раньше времени. Не длиннее 2000 знаков.
    nonisolated static func clean(_ text: String) -> String {
        let flat = text.split(whereSeparator: \.isNewline).joined(separator: " ").trimmingCharacters(in: .whitespaces)
        return String(flat.prefix(2000))
    }

    /// Скрипт получает tty и текст аргументами (`on run argv`), поэтому кавычки и обратные косые в задании ничего не ломают.
    nonisolated static func script(bundleID: String) -> String? {
        switch bundleID {
        case "com.apple.Terminal":
            return """
            on run argv
                set wanted to item 1 of argv
                set message to item 2 of argv
                tell application "Terminal"
                    repeat with w in windows
                        repeat with t in tabs of w
                            if tty of t is wanted then
                                do script message in t
                                return "ok"
                            end if
                        end repeat
                    end repeat
                end tell
                return "нет"
            end run
            """
        case "com.googlecode.iterm2":
            return """
            on run argv
                set wanted to item 1 of argv
                set message to item 2 of argv
                tell application "iTerm2"
                    repeat with w in windows
                        repeat with t in tabs of w
                            repeat with s in sessions of t
                                if tty of s is wanted then
                                    tell s to write text message
                                    return "ok"
                                end if
                            end repeat
                        end repeat
                    end repeat
                end tell
                return "нет"
            end run
            """
        default:
            return nil
        }
    }

    nonisolated static func sentText(project: String, russian: Bool) -> String {
        russian ? "Следующее задание отправлено · \(project)" : "Next task sent · \(project)"
    }

    nonisolated static func failedText(russian: Bool) -> String {
        russian ? "Не вышло отправить задание: окно агента не Terminal и не iTerm2" : "Could not send the task: the agent is not in Terminal or iTerm2"
    }

    /// Впечатывает задание во вкладку агента. false: вкладка не нашлась или терминал не тот.
    @MainActor static func deliver(_ text: String, to session: AgentSession) async -> Bool {
        guard let (host, tty) = TerminalJump.host(for: session), let tty, supported.contains(host.bundleID),
              let source = script(bundleID: host.bundleID) else { return false }
        let output = await Task.detached { () -> String in
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
            process.arguments = ["-e", source, tty, text]
            let pipe = Pipe()
            process.standardOutput = pipe
            process.standardError = FileHandle.nullDevice
            do { try process.run() } catch { return "" }
            let data = pipe.fileHandleForReading.readDataToEndOfFile()
            process.waitUntilExit()
            return String(decoding: data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
        }.value
        return output == "ok"
    }
}

/// Поле «следующее задание» под строкой занятой сессии.
struct NextTaskEditor: View {
    let session: AgentSession
    let onClose: () -> Void
    @State private var text = ""
    @FocusState private var focused: Bool

    var body: some View {
        HStack(spacing: 8) {
            TextField(String(localized: "Следующее задание: уйдёт агенту, когда он закончит"), text: $text)
                .textFieldStyle(.plain)
                .font(.system(size: 12))
                .focused($focused)
                .onSubmit(save)
                .padding(.horizontal, 10)
                .frame(height: 28)
                .background(RoundedRectangle(cornerRadius: 9).fill(Palette.hover))
                .overlay(RoundedRectangle(cornerRadius: 9).stroke(focused ? Palette.accent : Palette.cardBorder))
            Button(String(localized: "В очередь"), action: save)
                .buttonStyle(VisorButtonStyle(kind: .primary))
                .disabled(NextTask.clean(text).isEmpty)
        }
        .padding(.horizontal, 12)
        .padding(.bottom, 8)
        .onAppear {
            text = AgentCenter.shared.queuedTasks[session.id] ?? ""
            focused = true
        }
    }

    private func save() {
        AgentCenter.shared.queueTask(text, for: session.id)
        onClose()
    }
}
