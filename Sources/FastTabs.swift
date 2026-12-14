import Foundation

/// AppleScript внутри Visor, без запуска `osascript` на каждый вызов: команда доходит до браузера за 10–30 мс, а не за 150–250.
/// Все скрипты создаются и выполняются в одном своём потоке (NSAppleScript нельзя делить между потоками) и по очереди.
/// Каждый скрипт сам ограничивает ожидание (`with timeout`), поэтому зависший браузер не держит очередь дольше пары секунд.
final class InProcessScripts: @unchecked Sendable {
    static let shared = InProcessScripts()

    /// Своя очередь на каждое приложение: пауза Spotify не ждёт, пока браузер обработает вкладки.
    static func queue(_ app: String) -> InProcessScripts {
        lock.lock(); defer { lock.unlock() }
        if let known = queues[app] { return known }
        let made = InProcessScripts()
        queues[app] = made
        return made
    }
    private static let lock = NSLock()
    nonisolated(unsafe) private static var queues: [String: InProcessScripts] = [:]

    private let condition = NSCondition()
    private var jobs: [(source: String, cached: Bool, call: (name: String, arguments: [String])?, done: CheckedContinuation<String?, Never>)] = []
    /// Только в рабочем потоке.
    private var compiled: [String: NSAppleScript] = [:]

    private init() {
        let thread = Thread { [unowned self] in self.loop() }
        thread.name = "visor.applescript"
        thread.qualityOfService = .userInitiated
        thread.start()
    }

    /// Текст результата; nil при ошибке. `cached`: скрипт повторяется (опрос) и хранится собранным.
    /// `call`: вызвать обработчик скрипта (`on имя(a, b)`, имя строчными) с этими строками. Собранный скрипт один,
    /// меняются только аргументы, поэтому на повторную сборку время не тратится.
    func run(_ source: String, cached: Bool = true, call: (name: String, arguments: [String])? = nil) async -> String? {
        await withCheckedContinuation { done in
            condition.lock()
            jobs.append((source, cached, call, done))
            condition.signal()
            condition.unlock()
        }
    }

    private func loop() {
        while true {
            condition.lock()
            while jobs.isEmpty { condition.wait() }
            let job = jobs.removeFirst()
            condition.unlock()
            autoreleasepool {
                let script = compiled[job.source] ?? NSAppleScript(source: job.source)
                if job.cached { compiled[job.source] = script }
                var error: NSDictionary?
                let value: NSAppleEventDescriptor?
                if let call = job.call {
                    // Событие «вызов подпрограммы» AppleScript: ascr/psbr, имя в snam, аргументы списком.
                    let event = NSAppleEventDescriptor(eventClass: 0x6173_6372, eventID: 0x7073_6272, targetDescriptor: nil,
                                                       returnID: AEReturnID(-1), transactionID: AETransactionID(0))
                    event.setDescriptor(NSAppleEventDescriptor(string: call.name), forKeyword: 0x736E_616D)
                    let list = NSAppleEventDescriptor.list()
                    for (index, argument) in call.arguments.enumerated() { list.insert(NSAppleEventDescriptor(string: argument), at: index + 1) }
                    event.setDescriptor(list, forKeyword: 0x2D2D_2D2D)
                    value = script?.executeAppleEvent(event, error: &error)
                } else {
                    value = script?.executeAndReturnError(&error)
                }
                job.done.resume(returning: error == nil ? (value?.stringValue ?? "") : nil)
            }
        }
    }

    /// Строка AppleScript в кавычках.
    static func literal(_ text: String) -> String {
        "\"" + text.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
            .replacingOccurrences(of: "\n", with: " ") + "\""
    }
}

/// Музыкальные вкладки браузера: быстрый опрос «играет ли» и пауза всем, кроме одной.
enum FastTabs {
    struct Tab: Equatable, Sendable {
        let id: String
        let url: String
        let playing: Bool
        let song: String
    }

    /// Играет ли страница: по её `<audio>`/`<video>` со звуком. У SoundCloud по кнопке плеера, у Яндекса (звук вне страницы,
    /// а на странице пустое `<video>`) по состоянию, которое сайт сообщает macOS, иначе по кнопке паузы.
    static let probeJS = "(()=>{const ms=navigator.mediaSession;const song=(ms&&ms.metadata&&ms.metadata.title)||'';"
        + "const v=[...document.querySelectorAll('video,audio')].filter(m=>m.currentSrc||(isFinite(m.duration)&&m.duration>0));let p;"
        + "if(v.length)p=v.some(m=>!m.paused&&!m.ended);"
        + "else if(document.querySelector('.playControls__play'))p=!!document.querySelector('.playControls__play.playing');"
        + "else if(ms&&(ms.playbackState==='playing'||ms.playbackState==='paused'))p=ms.playbackState==='playing';"
        + "else p=[...document.querySelectorAll('button[aria-label]')].some(b=>['пауза','pause'].includes(b.getAttribute('aria-label').trim().toLowerCase()));"
        + "return (p?'1':'0')+'\\t'+location.href+'\\t'+song})()"

    private static var filter: String {
        WebService.all.map { "URL contains \"\($0.match)\"" }.joined(separator: " or ")
    }

    private static func execute(_ js: String, safari: Bool) -> String {
        safari ? "do JavaScript \(InProcessScripts.literal(js)) in t" : "execute t javascript \(InProcessScripts.literal(js))"
    }

    static func pollScript(browser: String, safari: Bool) -> String {
        """
        with timeout of 2 seconds
            tell application "\(browser)"
                set out to ""
                repeat with w in windows
                    repeat with t in (tabs of w whose \(filter))
                        try
                            set out to out & (\(execute(probeJS, safari: safari))) & (character id 10)
                        end try
                    end repeat
                end repeat
                return out
            end tell
        end timeout
        """
    }

    /// Скрипт с обработчиком `pausetabs(js)`: выполняет `js` во всех музыкальных вкладках браузера.
    static func pauseScript(browser: String, safari: Bool) -> String {
        """
        on pausetabs(js)
            with timeout of 2 seconds
                tell application "\(browser)"
                    repeat with w in windows
                        repeat with t in (tabs of w whose \(filter))
                            try
                                \(safari ? "do JavaScript js in t" : "execute t javascript js")
                            end try
                        end repeat
                    end repeat
                end tell
            end timeout
        end pausetabs
        """
    }

    /// Пауза на странице; вкладка с адресом `keepURL` или с песней `keepTitle` себя не трогает.
    static func pauseJS(keepURL: String? = nil, keepTitle: String? = nil) -> String {
        "(() => { const url = \(WebMusic.jsString(keepURL ?? "")), title = \(WebMusic.jsString(keepTitle ?? "")); "
            + "const m = navigator.mediaSession && navigator.mediaSession.metadata; "
            + "if ((url && location.href === url) || (title && m && m.title === title)) return 'keep'; return \(WebMusic.pauseJS); })()"
    }

    static func pause(browser: (name: String, bundleID: String, safari: Bool), js: String) async {
        _ = await InProcessScripts.queue(browser.bundleID).run(pauseScript(browser: browser.name, safari: browser.safari), call: ("pausetabs", [js]))
    }

    /// Во всех этих браузерах одновременно.
    static func pause(browsers: [(name: String, bundleID: String, safari: Bool)], js: String) async {
        await withTaskGroup(of: Void.self) { group in
            for browser in browsers { group.addTask { await pause(browser: browser, js: js) } }
        }
    }

    static func parse(_ output: String) -> [Tab] {
        output.split(separator: "\n").compactMap { line in
            let parts = line.split(separator: "\t", maxSplits: 2, omittingEmptySubsequences: false).map(String.init)
            guard parts.count == 3, parts[0] == "1" || parts[0] == "0" else { return nil }
            // Вкладку отличает её адрес.
            return Tab(id: parts[1], url: parts[1], playing: parts[0] == "1", song: parts[2])
        }
    }

    /// Какая вкладка только что начала играть. `before`: состояния прошлого опроса; nil, если браузер ещё не опрашивали
    /// (тогда уже играющее не считается началом). Новая вкладка, которая сразу играет, считается.
    static func started(_ tabs: [Tab], before: [String: Bool]?) -> Tab? {
        guard let before else { return nil }
        return tabs.first { $0.playing && before[$0.id] != true }
    }
}
