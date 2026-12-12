import AppKit
import Foundation

/// Итог работы агента одной строкой: «Готово: 4 файла, +120 −30, тесты прошли».
/// Цифры берутся из git в папке сессии (незакоммиченные изменения и новые файлы), результат тестов — из журнала
/// Claude Code: последняя команда тестов и то, завершилась ли она ошибкой.
struct AgentReport: Equatable, Sendable {
    var files: Int
    var insertions: Int
    var deletions: Int
    /// nil: тесты в этой сессии не запускали (или журнала нет, как у Codex).
    var tests: Bool?

    func text(russian: Bool = L10n.russian) -> String {
        var parts = [russian ? "Готово: \(files) \(AgentReports.filesWord(files, russian: true))" : "Done: \(files) \(files == 1 ? "file" : "files")"]
        parts.append("+\(insertions) −\(deletions)")
        if let tests {
            parts.append(russian ? (tests ? "тесты прошли" : "тесты упали") : (tests ? "tests passed" : "tests failed"))
        }
        return parts.joined(separator: ", ")
    }
}

enum AgentReports {
    /// «1 файл», «2 файла», «5 файлов».
    nonisolated static func filesWord(_ count: Int, russian: Bool) -> String {
        guard russian else { return count == 1 ? "file" : "files" }
        let tens = count % 100, ones = count % 10
        if (11...14).contains(tens) { return "файлов" }
        if ones == 1 { return "файл" }
        if (2...4).contains(ones) { return "файла" }
        return "файлов"
    }

    /// Вывод `git diff --numstat`: «12\t3\tпуть». У двоичных файлов вместо чисел «-», они считаются как файл без строк.
    nonisolated static func numstat(_ text: String) -> (files: Int, insertions: Int, deletions: Int) {
        var files = 0, plus = 0, minus = 0
        for line in text.split(separator: "\n") {
            let parts = line.split(separator: "\t", maxSplits: 2)
            guard parts.count == 3 else { continue }
            files += 1
            plus += Int(parts[0]) ?? 0
            minus += Int(parts[1]) ?? 0
        }
        return (files, plus, minus)
    }

    /// Команда похожа на запуск тестов.
    nonisolated static func isTestCommand(_ command: String) -> Bool {
        let text = command.lowercased()
        let patterns = [
            #"\b(npm|pnpm|yarn|bun)( run)? test"#, #"\b(pytest|jest|vitest|mocha|rspec|phpunit|ctest)\b"#,
            #"\b(swift|go|cargo|dotnet|mix|deno) test\b"#, #"\bxcodebuild\b.*\btest\b"#, #"\b(gradlew?|mvn) .*\btest\b"#,
            #"\bpython3? -m (pytest|unittest)\b"#, #"\bmake (test|check)\b"#,
        ]
        return patterns.contains { text.range(of: $0, options: .regularExpression) != nil }
    }

    /// Результат последней команды тестов в журнале Claude Code (JSON по строке на событие).
    /// Команда идёт в сообщении агента (`tool_use`), её итог — в следующем (`tool_result` с `is_error`).
    nonisolated static func testsPassed(transcript: String) -> Bool? {
        var testIDs = Set<String>()
        var last: Bool?
        for line in transcript.split(separator: "\n") {
            guard let object = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any],
                  let message = object["message"] as? [String: Any],
                  let content = message["content"] as? [[String: Any]] else { continue }
            for item in content {
                switch item["type"] as? String {
                case "tool_use":
                    if item["name"] as? String == "Bash", let id = item["id"] as? String,
                       let command = (item["input"] as? [String: Any])?["command"] as? String, isTestCommand(command) {
                        testIDs.insert(id)
                    }
                case "tool_result":
                    if let id = item["tool_use_id"] as? String, testIDs.contains(id) {
                        last = !(item["is_error"] as? Bool ?? false)
                    }
                default: break
                }
            }
        }
        return last
    }

    nonisolated private static func git(_ arguments: [String], in folder: String) async -> String? {
        await Shell.run("/usr/bin/git", ["-C", folder] + arguments)
    }

    /// Отчёт по папке сессии. nil: это не репозиторий git или в нём нет изменений.
    static func make(cwd: String, transcriptPath: String?) async -> AgentReport? {
        guard !cwd.isEmpty, await git(["rev-parse", "--is-inside-work-tree"], in: cwd)?.trimmingCharacters(in: .whitespacesAndNewlines) == "true" else { return nil }
        var stats = numstat(await git(["diff", "HEAD", "--numstat"], in: cwd) ?? "")
        // Новые файлы git diff не показывает: считаем их сами, строки только у текстовых до мегабайта.
        let untracked = (await git(["ls-files", "--others", "--exclude-standard"], in: cwd) ?? "").split(separator: "\n")
        for path in untracked {
            stats.files += 1
            let url = URL(fileURLWithPath: cwd).appendingPathComponent(String(path))
            if let size = (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize, size < 1_000_000,
               let text = try? String(contentsOf: url, encoding: .utf8) {
                stats.insertions += text.split(separator: "\n", omittingEmptySubsequences: false).count - (text.hasSuffix("\n") ? 1 : 0)
            }
        }
        let tests = await Task.detached { () -> Bool? in
            guard let transcriptPath, let text = try? String(contentsOfFile: transcriptPath, encoding: .utf8) else { return nil }
            return testsPassed(transcript: text)
        }.value
        guard stats.files > 0 || tests != nil else { return nil }
        return AgentReport(files: stats.files, insertions: stats.insertions, deletions: stats.deletions, tests: tests)
    }

    /// «Открыть изменения»: полный diff папки (вместе с новыми файлами) открывается в программе для .diff.
    static func openChanges(cwd: String) async {
        var diff = await git(["diff", "HEAD"], in: cwd) ?? ""
        for path in (await git(["ls-files", "--others", "--exclude-standard"], in: cwd) ?? "").split(separator: "\n") {
            diff += await git(["diff", "--no-index", "--", "/dev/null", String(path)], in: cwd) ?? ""
        }
        let name = (cwd as NSString).lastPathComponent.isEmpty ? "changes" : (cwd as NSString).lastPathComponent
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("Visor \(name).diff")
        guard (try? diff.write(to: url, atomically: true, encoding: .utf8)) != nil else { return }
        NSWorkspace.shared.open(url)
    }
}
