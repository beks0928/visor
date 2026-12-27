import AppKit
import AVFoundation
import SwiftUI
import WebKit

/// Отладочный режим `Visor --snapshot <папка>`: рисует остров в PNG, проверяет сохранение настроек
/// и разбор событий агентов и выходит. Нужен, чтобы проверять вид без права «запись экрана».
@MainActor
enum Snapshot {
    static func write(to directory: String) {
        let notch: CGFloat = 179
        let row: CGFloat = 32
        let closedSize = CGSize(width: notch + IslandLayout.leftWing + IslandLayout.rightWing, height: row)
        let openSize = CGSize(width: 860, height: 380)

        // Свои настройки для снимков: не трогаем то, что сохранил пользователь.
        let suite = "com.beksultan.visor.snapshot"
        UserDefaults(suiteName: suite)?.removePersistentDomain(forName: suite)
        let defaults = UserDefaults(suiteName: suite) ?? .standard

        let empty = IslandModel(defaults: defaults)
        save(ClosedIsland(model: empty, notchWidth: notch, rowHeight: row).frame(width: closedSize.width, height: closedSize.height),
             to: directory + "/closed.png")

        AgentCenter.shared.seedForSnapshot()
        let live = IslandModel(defaults: defaults)
        save(ClosedIsland(model: live, notchWidth: notch, rowHeight: row).frame(width: closedSize.width, height: closedSize.height),
             to: directory + "/closed-agent.png")
        live.rotation = 1
        save(ClosedIsland(model: live, notchWidth: notch, rowHeight: row).frame(width: closedSize.width, height: closedSize.height),
             to: directory + "/closed-agent-capsule.png")
        // Остров, снятый с выреза: у верхнего и нижнего края лежит капсулой по размеру содержимого, у бокового стоит
        // вертикально; раскрытый скруглён со всех сторон.
        let floating = IslandModel(defaults: defaults)
        floating.floating = true
        floating.dockEdge = .bottom
        for (index, name) in ["closed-docked", "closed-docked-agent"].enumerated() {
            floating.rotation = index
            save(ClosedIsland(model: floating, notchWidth: notch, rowHeight: row).frame(width: 216, height: EdgeDock.thickness),
                 to: directory + "/\(name).png")
        }
        floating.dockEdge = .right
        for (index, name) in ["closed-docked-side", "closed-docked-side-agent"].enumerated() {
            floating.rotation = index
            save(ClosedIsland(model: floating, notchWidth: notch, rowHeight: row)
                    .frame(width: EdgeDock.verticalWidth, height: EdgeDock.verticalLength),
                 to: directory + "/\(name).png")
        }
        floating.rotation = 0
        floating.dockEdge = .bottom
        // Модуль «Трекпад»: уровень на вырезе, у нижнего и у бокового края, в раскрытом острове, и когда таблетка спрятана.
        EdgeLevel.shared.show(EdgeReading(control: .volume, level: 0.62))
        save(ClosedIsland(model: live, notchWidth: notch, rowHeight: row).frame(width: closedSize.width, height: closedSize.height),
             to: directory + "/closed-level.png")
        save(ClosedIsland(model: floating, notchWidth: notch, rowHeight: row).frame(width: 216, height: EdgeDock.thickness),
             to: directory + "/closed-docked-level.png")
        save(OpenIsland(model: live, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height + 160),
             to: directory + "/open-level.png")
        EdgeLevel.shared.show(EdgeReading(control: .brightness, level: 0.31))
        floating.dockEdge = .right
        save(ClosedIsland(model: floating, notchWidth: notch, rowHeight: row).frame(width: EdgeDock.verticalWidth, height: EdgeDock.verticalLength),
             to: directory + "/closed-docked-side-level.png")
        floating.dockEdge = .bottom
        save(VStack(spacing: 6) {
            ForEach(Array([EdgeReading(control: .volume, level: 0), EdgeReading(control: .volume, level: 0.4, muted: true), EdgeReading(control: .volume, level: 1),
                           EdgeReading(control: .volume, level: nil), EdgeReading(control: .brightness, level: 1), EdgeReading(control: .brightness, level: nil)].enumerated()), id: \.offset) { _, reading in
                HStack { EdgeLevelPill(reading: reading); EdgeLevelChip(reading: reading) }.frame(width: 200, alignment: .leading)
            }
        }.padding(8).background(Color.black).foregroundStyle(Palette.text), to: directory + "/level-states.png")
        EdgeLevel.shared.clear()
        // Подсветка, пока остров тащат: правый край с местом для стоячей капсулы, нижний край, место на вырезе.
        let glowScreen = NSRect(x: 0, y: 0, width: 760, height: 480)
        let glowArea = NSRect(x: 0, y: 0, width: 760, height: 456)
        let glowHome = NSRect(x: 188, y: 456, width: 384, height: 24)
        let targets = [
            ("dock-overlay-right", EdgeDock.target(center: CGPoint(x: 700, y: 260), area: glowArea, home: glowHome,
                                                   lying: CGSize(width: 150, height: 36), standing: CGSize(width: 44, height: 92))),
            ("dock-overlay-bottom", EdgeDock.target(center: CGPoint(x: 300, y: 120), area: glowArea, home: glowHome,
                                                    lying: CGSize(width: 150, height: 36), standing: CGSize(width: 44, height: 92))),
            ("dock-overlay-home", EdgeDock.target(center: CGPoint(x: 380, y: 450), area: glowArea, home: glowHome,
                                                  lying: CGSize(width: 150, height: 36), standing: CGSize(width: 44, height: 92))),
        ]
        for (index, entry) in targets.enumerated() {
            let glow = DockHighlight()
            glow.show(entry.1, area: glowArea, screen: glowScreen)
            // На тёмном и на светлом фоне: свет должен читаться на обоих.
            save(DockOverlayView(state: glow).frame(width: glowScreen.width, height: glowScreen.height)
                    .background(index == 1 ? Color(white: 0.92) : Color(red: 0.16, green: 0.2, blue: 0.3)),
                 to: directory + "/\(entry.0).png")
        }
        save(OpenIsland(model: floating, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-floating.png")

        let agents = IslandModel(defaults: defaults)
        save(OpenIsland(model: agents, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-agents.png")
        // Подсказка над второй вкладкой и над кнопкой «Свернуть» у правого края.
        HintCenter.shared.preview(Hint(title: IslandTab.chat.title, detail: IslandTab.chat.detail, keys: ["2"]),
                                  rect: CGRect(x: 52, y: rowHeightHint(row), width: 34, height: 34))
        save(OpenIsland(model: agents, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-hint-tab.png")
        HintCenter.shared.preview(Hint(title: "Свернуть", detail: "Остров уходит обратно в вырез.", keys: ["Esc"]),
                                  rect: CGRect(x: openSize.width - 48, y: rowHeightHint(row), width: 34, height: 34))
        save(OpenIsland(model: agents, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-hint-edge.png")
        HintCenter.shared.preview(nil, rect: .zero)

        let sound = IslandModel(defaults: defaults)
        sound.page = .settings
        sound.settingsTab = .sound
        save(OpenIsland(model: sound, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-settings-sound.png")

        let power = IslandModel(defaults: defaults)
        power.page = .settings
        power.settingsTab = .awake
        save(OpenIsland(model: power, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-settings-power.png")

        let chatSettings = IslandModel(defaults: defaults)
        chatSettings.page = .settings
        chatSettings.settingsTab = .chat
        save(OpenIsland(model: chatSettings, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-settings-chat.png")

        let addPage = IslandModel(defaults: defaults)
        addPage.page = .add
        save(OpenIsland(model: addPage, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-add.png")
        addPage.setModule(.trackpad, enabled: true)
        save(OpenIsland(model: addPage, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-add-trackpad.png")
        save(TrackpadModuleSettings(status: .missing).frame(width: 400).padding(8).background(Color.black).foregroundStyle(Palette.text),
             to: directory + "/trackpad-missing.png")

        let connect = IslandModel(defaults: defaults)
        connect.page = .settings
        connect.settingsTab = .agents
        save(OpenIsland(model: connect, rowHeight: row, onClose: {}).frame(width: openSize.width, height: openSize.height),
             to: directory + "/open-settings-agents.png")

        // Что изменится в настоящих файлах, только чтение: ничего не записывается.
        for target in AgentTarget.allCases {
            guard let plan = try? AgentInstaller.plan(target, install: true) else {
                print("plan \(target.rawValue): ошибка чтения")
                continue
            }
            print("plan \(target.rawValue): +\(plan.diff.filter { $0.kind == .added }.count) −\(plan.diff.filter { $0.kind == .removed }.count), копия: \(plan.hasBackup)")
            save(PlanConfirm(plan: plan, onCancel: {}, onApply: {}).padding(14).frame(width: 860, height: 380).background(Color.black),
                 to: directory + "/plan-\(target.rawValue).png")
        }

        // Обновление уже подключённых хуков при запуске: только расчёт, ничего не записывается.
        if let upgrade = AgentInstaller.upgradePlan(.claude) {
            print("upgrade claude: обновит \(upgrade.diff.count) строк(и): " + upgrade.diff.map { ($0.kind == .added ? "+" : "−") + $0.text.trimmingCharacters(in: .whitespaces) }.joined(separator: " | "))
        } else {
            print("upgrade claude: не нужно или правки не только наши")
        }
        if let plan = try? AgentInstaller.plan(.claude, install: true, feature: .limits) {
            print("plan limits: +\(plan.diff.filter { $0.kind == .added }.count) −\(plan.diff.filter { $0.kind == .removed }.count), прежняя строка: \(plan.previousStatusLine ?? "нет")")
            save(PlanConfirm(plan: plan, onCancel: {}, onApply: {}).padding(14).frame(width: 860, height: 380).background(Color.black),
                 to: directory + "/plan-limits.png")
        }

        // Капсула лимитов для свёрнутого острова.
        let limitsModel = IslandModel(defaults: defaults)
        limitsModel.rotation = 2
        save(ClosedIsland(model: limitsModel, notchWidth: notch, rowHeight: row).frame(width: closedSize.width, height: closedSize.height),
             to: directory + "/closed-limits.png")

        AgentCenter.shared.clearForSnapshot()
        print(shelfSelfTest(renderTo: directory) ? "shelf: OK" : "shelf: FAIL")
        print(clipboardSelfTest(renderTo: directory) ? "clipboard: OK" : "clipboard: FAIL")
        print(timeSelfTest(renderTo: directory) ? "time: OK" : "time: FAIL")
        print(plansSelfTest(renderTo: directory) ? "plans: OK" : "plans: FAIL")
        print(toolsSelfTest(renderTo: directory) ? "tools: OK" : "tools: FAIL")
        print(devSelfTest(renderTo: directory) ? "dev: OK" : "dev: FAIL")
        print(mediaSelfTest(renderTo: directory) ? "media: OK" : "media: FAIL")
        print(lyricsSelfTest() ? "lyrics: OK" : "lyrics: FAIL")
        print(prefsSelfTest(renderTo: directory) ? "prefs: OK" : "prefs: FAIL")
        print(sessionFilesSelfTest() ? "sessions: OK" : "sessions: FAIL")
        print(keysSelfTest(renderTo: directory) ? "keys: OK" : "keys: FAIL")
        print(limitsSelfTest() ? "limits: OK" : "limits: FAIL")
        print(persistenceSelfTest() ? "persistence: OK" : "persistence: FAIL")
        print(agentFlowSelfTest() ? "agent flow: OK" : "agent flow: FAIL")
        print(socketSelfTest() ? "socket relay: OK" : "socket relay: FAIL")
        print(uxSelfTest(renderTo: directory) ? "ux: OK" : "ux: FAIL")
        // Вопрос об обновлении над страницей раскрытого острова.
        save(UpdateBanner(checker: UpdateChecker(previewLatest: "9.9.9")).frame(width: 832).padding(14), to: "\(directory)/update-banner.png")
        // Знаки сервисов без приложения на Mac (выбор источника в плеере).
        save(HStack(spacing: 12) {
            ForEach(MusicApp.all) { app in
                VStack(spacing: 5) {
                    ServiceLogo(appID: app.id, tint: app.tint).frame(width: 34, height: 34)
                    Text(app.name).font(.system(size: 11, weight: .medium)).foregroundStyle(.white)
                }
                .frame(width: 92, height: 76)
            }
        }.padding(12), to: "\(directory)/service-logos.png")
        for event in SoundEvent.allCases {
            let player = try? AVAudioPlayer(data: SoundEngine.synthesize(event))
            print("sound \(event.rawValue): \(player.map { String(format: "%.2f с", $0.duration) } ?? "ошибка")")
        }
        // Звук таймера: громкость самых громких 300 мс около −10 дБ, пик не выше −1 дБ.
        let harp = SoundEngine.harp().dropFirst(44)
        let values = stride(from: harp.startIndex, to: harp.endIndex - 1, by: 2).map { i in
            Double(Int16(bitPattern: UInt16(harp[i]) | UInt16(harp[i + 1]) << 8)) / Double(Int16.max)
        }
        let window = 13230
        let loudest = stride(from: 0, to: values.count - window, by: window / 4).map { start in
            (values[start..<start + window].reduce(0) { $0 + $1 * $1 } / Double(window)).squareRoot()
        }.max() ?? 0
        let rms = 20 * log10(max(loudest, 1e-9)), peak = 20 * log10(max(values.map(abs).max() ?? 0, 1e-9))
        print(String(format: "sound timer loudness: %@ (%.1f дБ, пик %.1f дБ)", (abs(rms + 10) < 1.5 && peak <= -0.9) ? "OK" : "FAIL", rms, peak))
    }

    /// Полка во временной папке: копии, выбор, удаление, сохранение и слежение за скриншотами.
    private static func shelfSelfTest(renderTo directory: String) -> Bool {
        let fm = FileManager.default
        let tmp = fm.temporaryDirectory.appendingPathComponent("visor-shelf-test-\(UUID().uuidString)")
        let root = tmp.appendingPathComponent("store"), shots = tmp.appendingPathComponent("shots"), source = tmp.appendingPathComponent("source")
        try? fm.createDirectory(at: shots, withIntermediateDirectories: true)
        try? fm.createDirectory(at: source, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: tmp) }

        func image(_ color: NSColor) -> NSImage {
            let image = NSImage(size: NSSize(width: 160, height: 100))
            image.lockFocus()
            color.setFill()
            NSRect(x: 0, y: 0, width: 160, height: 100).fill()
            image.unlockFocus()
            return image
        }
        func pngData(_ color: NSColor) -> Data {
            guard let tiff = image(color).tiffRepresentation, let rep = NSBitmapImageRep(data: tiff) else { return Data() }
            return rep.representation(using: .png, properties: [:]) ?? Data()
        }
        let colors: [NSColor] = [.systemIndigo, .systemTeal, .systemOrange, .systemPink]
        var urls: [URL] = []
        for (index, color) in colors.enumerated() {
            let url = source.appendingPathComponent("Снимок экрана \(index + 1).png")
            try? pngData(color).write(to: url)
            urls.append(url)
        }
        let note = source.appendingPathComponent("Расписание.txt")
        try? Data("урок 1".utf8).write(to: note)
        urls.append(note)

        let store = ShelfStore(root: root)
        let added = store.add(urls: urls)
        let copied = store.items.allSatisfy { fm.fileExists(atPath: store.url(for: $0).path) }
        let originalsStay = urls.allSatisfy { fm.fileExists(atPath: $0.path) }
        let addOK = added == 5 && store.items.count == 5 && copied && originalsStay

        // Выбор: клик, Shift+клик, повторный клик по единственной выбранной.
        let ids = store.items.map(\.id)
        store.select(ids[0], extend: false)
        let one = store.selection == [ids[0]]
        store.select(ids[1], extend: true)
        let two = store.selection == [ids[0], ids[1]]
        store.select(ids[1], extend: true)
        let backToOne = store.selection == [ids[0]]
        store.select(ids[0], extend: false)
        let cleared = store.selection.isEmpty
        // Перетаскивание невыбранной карточки делает её единственным выбором, выбранной уносит всю выборку.
        let single = store.dragURLs(starting: ids[2]).count == 1
        store.select(ids[3], extend: true)
        let group = store.dragURLs(starting: ids[3]).count == 2
        let selectOK = one && two && backToOne && cleared && single && group

        // Снимок для просмотра: две выбранные карточки.
        for item in store.items {
            let color = colors[Int(item.name.last { $0.isNumber }.map(String.init) ?? "1")! % colors.count]
            store.primeThumbnail(image(color), for: item.id)
        }
        store.selection = [ids[0], ids[2]]
        let page = ShelfPage(model: IslandModel(defaults: UserDefaults(suiteName: "com.beksultan.visor.snapshot") ?? .standard), store: store)
        save(page.padding(14).frame(width: 860, height: 340, alignment: .top).background(Color.black), to: directory + "/shelf.png")

        // Удаление чистит файл и запись, выбор убирается.
        let doomed = store.items[0]
        let doomedFolder = store.url(for: doomed).deletingLastPathComponent()
        store.remove([doomed.id])
        let removeOK = store.items.count == 4 && !fm.fileExists(atPath: doomedFolder.path) && !store.selection.contains(doomed.id)
        let reloaded = ShelfStore(root: root)
        let persistOK = reloaded.items.map(\.id) == store.items.map(\.id)

        // Скриншоты: подходящий файл попадает на полку, обычный нет.
        let watcher = ScreenshotWatcher(directory: shots, store: store)
        watcher.start()
        let before = store.items.count
        try? pngData(.systemGreen).write(to: shots.appendingPathComponent("Screenshot 2026-10-31 at 22.30.00.png"))
        try? Data("не снимок".utf8).write(to: shots.appendingPathComponent("notes.txt"))
        try? pngData(.systemRed).write(to: shots.appendingPathComponent("photo.png")) // не по имени, без пометки системы
        let end = Date().addingTimeInterval(4)
        while store.items.count == before, Date() < end { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        // даём шанс лишним файлам попасть на полку, если бы фильтр был неверным
        let settle = Date().addingTimeInterval(1.2)
        while Date() < settle { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        watcher.stop()
        let watchOK = store.items.count == before + 1 && store.items.first?.isScreenshot == true
            && store.items.first?.name.hasPrefix("Screenshot") == true

        print("shelf: add=\(addOK) select=\(selectOK) remove=\(removeOK) persist=\(persistOK) watch=\(watchOK)")
        return addOK && selectOK && removeOK && persistOK && watchOK
    }

    /// Буфер на отдельном буфере обмена во временной папке: история, закрепы, секреты, цвета, сниппеты.
    private static func clipboardSelfTest(renderTo directory: String) -> Bool {
        let fm = FileManager.default
        let tmp = fm.temporaryDirectory.appendingPathComponent("visor-clip-test-\(UUID().uuidString)")
        try? fm.createDirectory(at: tmp, withIntermediateDirectories: true)
        let formatKey = "clipboard.colorFormat"
        let savedFormat = UserDefaults.standard.string(forKey: formatKey) // тест не должен менять настройку пользователя
        let pb = NSPasteboard.withUniqueName()
        defer {
            try? fm.removeItem(at: tmp)
            pb.releaseGlobally()
            if let savedFormat { UserDefaults.standard.set(savedFormat, forKey: formatKey) } else { UserDefaults.standard.removeObject(forKey: formatKey) }
        }
        let store = ClipboardStore(pasteboard: pb, directory: tmp)

        func put(_ text: String, extra: [NSPasteboard.PasteboardType] = []) {
            pb.clearContents()
            pb.declareTypes([.string] + extra, owner: nil)
            pb.setString(text, forType: .string)
            for type in extra { pb.setString("1", forType: type) }
        }

        put("привет"); store.poll()
        let first = store.items.count == 1 && store.items.first?.text == "привет"
        put("привет"); store.poll()
        let dedupe = store.items.count == 1
        put("пароль123", extra: [NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType")]); store.poll()
        let secret = store.items.count == 1 && !store.items.contains { $0.text == "пароль123" }
        put("#5B8CFF"); store.poll()
        put("https://github.com/example/project"); store.poll()
        let kinds = store.items.first { $0.text == "#5B8CFF" }?.kind == .color
            && store.items.first { $0.text.hasPrefix("https") }?.kind == .link
            && store.items.first { $0.text == "привет" }?.kind == .text

        // Запись с цветом берём заранее: лимит ниже вытеснит её из истории.
        guard let color = store.items.first(where: { $0.text == "#5B8CFF" }) else { return false }

        // Закреп переживает переполнение истории, остальное вытесняется по лимиту.
        if let target = store.items.first(where: { $0.text == "привет" }) { store.togglePin(target.id) }
        for index in 0..<50 { store.record("запись \(index)") }
        let limit = store.items.filter { !$0.pinned }.count == ClipboardStore.limit
            && store.items.contains { $0.text == "привет" && $0.pinned }

        // Своя запись в буфер не попадает в историю повторно.
        let before = store.items.count
        if let top = store.items.first { store.copy(top) }
        store.poll()
        let own = store.items.count == before && pb.string(forType: .string) == "запись 49"

        // Цвет копируется в выбранном формате.
        store.setColorFormat(.rgb); store.copy(color)
        let rgb = pb.string(forType: .string) == "rgb(91, 140, 255)"
        store.setColorFormat(.swiftUI); store.copy(color)
        let swift = pb.string(forType: .string) == "Color(red: 0.357, green: 0.549, blue: 1.000)"
        store.setColorFormat(.hex)
        store.addPicked((91, 140, 255)) // пипетка: тот же цвет, поднимается наверх
        let pick = store.items.first?.text == "#5B8CFF" && pb.string(forType: .string) == "#5B8CFF"

        // Хранение: на диске только закреплённое, сниппеты правятся руками.
        let reloaded = ClipboardStore(pasteboard: pb, directory: tmp)
        let pinnedOnly = reloaded.items.count == 1 && reloaded.items.first?.text == "привет" && reloaded.items.first?.pinned == true
        store.addSnippet(title: "Адрес", text: "Алматы, ул. Примерная 12")
        let snippetSaved = ClipboardStore(pasteboard: pb, directory: tmp).snippets.map(\.title) == ["Адрес"]
        let edited = #"[{"id":"11111111-1111-1111-1111-111111111111","title":"Почта","text":"a@b.c"},{"id":"22222222-2222-2222-2222-222222222222","title":"Телефон","text":"+7 700 000 00 00"}]"#
        try? Data(edited.utf8).write(to: tmp.appendingPathComponent("snippets.json"))
        store.reloadSnippets()
        let externalEdit = store.snippets.map(\.title) == ["Почта", "Телефон"] && store.snippets.allSatisfy { !$0.pinned }
        // Закрепленный сниппет встаёт первым и остаётся так после перезапуска.
        if let second = store.snippets.last { store.toggleSnippetPin(second.id) }
        let pinnedFirst = store.orderedSnippets.map(\.title) == ["Телефон", "Почта"]
        let pinSaved = ClipboardStore(pasteboard: pb, directory: tmp).orderedSnippets.first?.title == "Телефон"
        if let second = store.snippets.last { store.toggleSnippetPin(second.id) }
        let unpinned = store.orderedSnippets.map(\.title) == ["Почта", "Телефон"]
        let snippetPin = pinnedFirst && pinSaved && unpinned

        // Вид для просмотра.
        let show = ClipboardStore(pasteboard: pb, directory: tmp.appendingPathComponent("show"))
        for text in ["https://github.com/example/project", "#FFB454", "npm run dev -- --port 5173", "#5B8CFF",
                     "name@example.com", "+7 700 000 00 00", "Город, ул. Примерная 12"] { show.record(text) }
        for text in ["+7 700 000 00 00", "name@example.com"] {
            if let item = show.items.first(where: { $0.text == text }) { show.togglePin(item.id) }
        }
        show.addSnippet(title: "Адрес", text: "Алматы, ул. Примерная 12")
        show.addSnippet(title: "Телефон", text: "+7 700 000 00 00")
        show.addSnippet(title: "Почта", text: "name@example.com")
        let model = IslandModel(defaults: UserDefaults(suiteName: "com.beksultan.visor.snapshot") ?? .standard)
        save(ClipboardPage(model: model, store: show).padding(14).frame(width: 860, height: 380, alignment: .top).background(Color.black),
             to: directory + "/clipboard.png")

        print("clipboard: first=\(first) dedupe=\(dedupe) secret=\(secret) kinds=\(kinds) limit=\(limit) own=\(own) rgb=\(rgb) swift=\(swift) pick=\(pick) pinnedOnly=\(pinnedOnly) snippet=\(snippetSaved) edit=\(externalEdit)")
        print("clipboard: snippetPin=\(snippetPin)")
        return first && dedupe && secret && kinds && limit && own && rgb && swift && pick && pinnedOnly && snippetSaved && externalEdit && snippetPin
    }

    /// Инструменты: калькулятор, проценты, единицы, валюты, курсы и их хранение.
    private static func toolsSelfTest(renderTo directory: String) -> Bool {
        // Ожидаемые ответы ниже записаны по-русски: проверяем русские ответы и при английском интерфейсе.
        UnitsEngine.forceRussian = true
        defer { UnitsEngine.forceRussian = false }
        var failures: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failures.append(name) } }
        func norm(_ text: String?) -> String? {
            text?.replacingOccurrences(of: "\u{00A0}", with: " ").replacingOccurrences(of: "\u{202F}", with: " ")
        }
        let rates = RateTable.builtIn
        func run(_ text: String, defaultCurrency: String = "KZT") -> ToolResult? {
            ToolsEngine.evaluate(text, rates: rates, defaultCurrency: defaultCurrency)
        }
        func value(_ text: String, _ expected: String?, defaultCurrency: String = "KZT") {
            let got = norm(run(text, defaultCurrency: defaultCurrency)?.value)
            expect("«\(text)» → \(expected ?? "ничего"), а получено \(got ?? "ничего")", got == expected)
        }

        // График курса: пара и сумма берутся из строки, архив разбирается по базовой валюте.
        let chartPair = run("100 usd в kzt")?.pair
        expect("график: пара и сумма из строки", chartPair == CurrencyPair(from: "USD", to: "KZT", amount: 100) && chartPair?.key == "USD>KZT")
        expect("график: у процентов пары нет", run("15% от 84000")?.pair == nil)
        let archive = Data(#"{"date":"2026-11-04","try":{"kzt":8.95,"usd":0.0238,"bad":0}}"#.utf8)
        let archived = RateHistory.parse(archive, base: "TRY")
        expect("график: разбор архива курсов", archived?["kzt"] == 8.95 && archived?["bad"] == nil && RateHistory.parse(archive, base: "USD") == nil)

        let gridNow = Date()
        let gridToday = RateHistory.gridDays(now: gridNow).map(\.text)
        let gridTomorrow = RateHistory.gridDays(now: gridNow.addingTimeInterval(86400)).map(\.text)
        expect("история: сетка из 10 дат, назавтра почти та же", gridToday.count == 10 && Set(gridToday).intersection(gridTomorrow).count >= 9)
        let historyFile = URL(fileURLWithPath: directory).appendingPathComponent("rate-history-test.json")
        let seeded = Dictionary(uniqueKeysWithValues: gridToday.enumerated().map { ("TRY>KZT|" + $1, 8.0 + Double($0) * 0.1) })
        try? FileManager.default.createDirectory(atPath: directory, withIntermediateDirectories: true)
        try? JSONEncoder().encode(seeded).write(to: historyFile)
        let cachedHistory = RateHistory(file: historyFile)
        cachedHistory.load(CurrencyPair(from: "TRY", to: "KZT", amount: 100), live: 9.2)
        expect("история: кеш с диска рисует график сразу, без сети",
               cachedHistory.points.count == 11 && !cachedHistory.isLoading && !cachedHistory.failed && cachedHistory.points.last?.rate == 9.2)
        try? FileManager.default.removeItem(at: historyFile)

        // Валюты: свободный ввод, знак или слово, валюта по умолчанию.
        value("310$ в тенге", "140 538 ₸")
        value("100 долларов", "45 335 ₸")
        value("100 usd", "45 335 ₸")
        value("$100", "45 335 ₸")
        value("100usd в kzt", "45 335 ₸")
        value("5000 тг в евро", "9,88 €")
        value("€50 to usd", "55,83 $")
        value("100 тенге", "0,2206 $")
        value("100 в usd", "0,2206 $")
        value("100 usd", "8 041 ₽", defaultCurrency: "RUB") // валюта по умолчанию рубли
        value("100PLN в EUR", "22,72 €")
        expect("2.5к фунтов в рубли", norm(run("2.5к фунтов в рубли")?.headline)?.hasPrefix("2 500 £ =") == true)
        expect("1,5 млн руб в тенге", norm(run("1,5 млн руб в тенге")?.headline)?.hasPrefix("1 500 000 ₽ =") == true)
        expect("курс в подписи", run("310$ в тенге")?.detail == "Курс: 1 USD = 453,35 KZT")
        expect("другие валюты", norm(run("310$ в тенге")?.extras.joined(separator: " | ")) == "277,64 € | 24 927 ₽")

        // Проценты и калькулятор.
        value("15% от 84 000", "12 600")
        value("84000 + 15%", "96 600")
        value("12*(3+4)", "84")
        value("0xFF + 12", "267")
        value("2^3^2", "512")
        value("1 000 000 / 8", "125 000")
        value("10 / 0", nil)
        value("310", nil)
        value("привет", nil)

        // Единицы.
        value("5 миль в км", "8,0467 км")
        value("72 f в c", "22,2222 °C")
        value("180 см в футы", "5,9055 фут")
        value("100 km/h in mph", "62,1371 миль/ч")
        value("5 фунтов в кг", "2,268 кг")
        value("20 c в k", "293,15 K")
        value("1 гб в мб", "1 000 МБ")
        // Слова в любом числе и падеже, «градусы» без шкалы это Цельсий, единица из нескольких слов.
        value("72 фаренгейты в градусы", "22,2222 °C")
        value("72 фаренгейта в цельсии", "22,2222 °C")
        value("72 градуса по фаренгейту в градусы цельсия", "22,2222 °C")
        value("20 градусов в фаренгейты", "68 °F")
        value("300 кельвинов в градусы", "26,85 °C")
        value("72 fahrenheit to celsius", "22,2222 °C")
        value("72 degrees f to c", "22,2222 °C")
        value("2 гигабайта в мегабайты", "2 000 МБ")
        value("500 миллиграммов в граммы", "0,5 г")
        value("3 kilometers to miles", "1,8641 миль")
        value("10 узлов в км/ч", "18,52 км/ч")
        value("5 градусов в км", nil)
        expect("фунты в валюте", run("100 фунтов в рубли")?.kind == .currency)
        // Больше 1200 запросов, которые люди реально набирают: единицы, калькулятор, валюты.
        let broken = ToolsRegression.failures()
        expect("запросы из списка: " + broken.prefix(5).joined(separator: "; "), broken.isEmpty)

        // Курсы: разбор ответа, неудачный запрос, настоящий запрос и кеш.
        func sample(_ count: Int) -> Data {
            var rows = ["\"USD\":1"]
            for index in 0..<count { rows.append("\"C\(index)\":\(index + 2).5") }
            return Data("{\"result\":\"success\",\"time_last_update_unix\":1793404951,\"rates\":{\(rows.joined(separator: ","))}}".utf8)
        }
        let parsed = try? RatesStore.parse(sample(30))
        expect("разбор курсов", parsed?.perUSD.count == 31 && parsed?.updated == Date(timeIntervalSince1970: 1_793_404_951))
        expect("слишком мало курсов", (try? RatesStore.parse(sample(5))) == nil)
        expect("не успех", (try? RatesStore.parse(Data(#"{"result":"error"}"#.utf8))) == nil)

        let fm = FileManager.default
        let tmp = fm.temporaryDirectory.appendingPathComponent("visor-rates-test-\(UUID().uuidString)")
        try? fm.createDirectory(at: tmp, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: tmp) }
        final class Flag { var done = false }
        func pump(_ flag: Flag, seconds: TimeInterval) {
            let end = Date().addingTimeInterval(seconds)
            while !flag.done, Date() < end { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        }

        let offline = RatesStore(directory: tmp, endpoint: URL(string: "http://127.0.0.1:9/")!)
        let offlineFlag = Flag()
        Task { await offline.refresh(); offlineFlag.done = true }
        pump(offlineFlag, seconds: 15)
        expect("без сети остаётся встроенный курс", offline.lastError != nil && offline.table == .builtIn && offline.isStale)

        let live = RatesStore(directory: tmp)
        let liveFlag = Flag()
        Task { await live.refresh(); liveFlag.done = true }
        pump(liveFlag, seconds: 20)
        var network = "нет сети, настоящий запрос пропущен"
        if live.lastError == nil {
            let kzt = live.table.perUSD["KZT"] ?? 0
            expect("настоящие курсы", live.table.perUSD.count > 100 && (200...900).contains(kzt) && !live.isStale)
            let cached = RatesStore(directory: tmp, endpoint: URL(string: "http://127.0.0.1:9/")!)
            expect("кеш курсов", cached.table.perUSD.count == live.table.perUSD.count && !cached.isStale)
            network = "курсы получены: \(live.table.perUSD.count) валют, 1 USD = \(Int(kzt)) KZT"
        }

        // Вид.
        let model = IslandModel(defaults: UserDefaults(suiteName: "com.beksultan.visor.snapshot") ?? .standard)
        save(ToolsPage(model: model).padding(14).frame(width: 860, height: 520, alignment: .top).background(Color.black),
             to: directory + "/tools.png")
        save(ToolsPage(model: model, translate: true).padding(14).frame(width: 860, height: 380, alignment: .top).background(Color.black),
             to: directory + "/tools-translate.png")
        let preset = TranslateModel()
        preset.text = "привет"
        preset.output = "hello"
        preset.status = .failed("Нет связи с Google. Проверьте интернет и нажмите «Повторить».")
        save(TranslateTool(model: model, state: preset).padding(14).frame(width: 860, height: 380, alignment: .top).background(Color.black),
             to: directory + "/tools-translate-download.png")

        // Направление перевода: язык по буквам, «Авто» и выбранный язык.
        let direction = TranslateModel()
        direction.text = "привет"
        let ruToEn = direction.sourceLanguage.minimalIdentifier == "ru" && direction.targetLanguage.minimalIdentifier == "en"
        direction.text = "hello"
        let enToRu = direction.sourceLanguage.minimalIdentifier == "en" && direction.targetLanguage.minimalIdentifier == "ru"
        direction.target = .german
        expect("направление перевода", ruToEn && enToRu && direction.targetLanguage.minimalIdentifier == "de"
               && TranslateModel.name(Locale.Language(identifier: "ru")) == "русский")

        // Разбор ответа Google и запрос.
        let sample = Data(#"[[["Привет, ","Hello, ",null,null,1],["мир","world",null,null,1]],null,"en"]"#.utf8)
        let googleParsed = GoogleTranslate.parse(sample)
        expect("разбор ответа Google", googleParsed == GoogleTranslate.Result(text: "Привет, мир", detected: "en")
               && GoogleTranslate.parse(Data("[]".utf8)) == nil)
        let body = String(data: GoogleTranslate.request(text: "a&b привет", target: "ru").httpBody ?? Data(), encoding: .utf8) ?? ""
        expect("запрос Google", body.contains("tl=ru") && body.contains("sl=auto") && body.contains("q=a%26b%20%D0%BF"))
        direction.target = .chinese
        expect("китайский для Google", direction.googleCode == "zh-CN")
        let googleFlag = Flag()
        var googleText: String?
        Task { googleText = (try? await GoogleTranslate.translate("привет", to: "en"))?.text; googleFlag.done = true }
        pump(googleFlag, seconds: 15)
        if let googleText {
            expect("настоящий перевод Google", googleText.lowercased().contains("hello") || googleText.lowercased().contains("hi"))
            network += "; Google: привет → \(googleText)"
        } else {
            network += "; Google недоступен"
        }

        print("tools: \(failures.isEmpty ? "все проверки" : "провалены:\n  " + failures.joined(separator: "\n  ")); \(network)")
        return failures.isEmpty
    }

    /// Страница, которая играет как Яндекс Музыка: звук в `<audio>` вне страницы, на странице пустое `<video>`,
    /// кнопки отданы macOS. Окно Visor должно видеть песню, что она играет, и жать кнопки самого сайта.
    private static func embeddedPlayerSelfTest() -> Bool {
        // Звук не играет по-настоящему (скрытая страница его не запустит): `<audio>` вне страницы изображает себя сам,
        // а перехват видит его, как настоящий, потому что сайт вызывает у него обычный play().
        let html = """
        <html><body><video></video><script>
        window.calls = [];
        const a = new Audio();
        HTMLMediaElement.prototype.play.call(a).catch(() => {});
        let paused = false, time = 30;
        Object.defineProperty(a, 'paused', { get: () => paused });
        Object.defineProperty(a, 'ended', { get: () => false });
        Object.defineProperty(a, 'duration', { get: () => 200 });
        Object.defineProperty(a, 'currentTime', { get: () => time, set: v => { time = v; } });
        const ms = navigator.mediaSession;
        ms.metadata = new MediaMetadata({ title: 'Әдемі', artist: 'Kairat Nurtas' });
        ms.playbackState = 'playing';
        ms.setActionHandler('play', () => { calls.push('play'); paused = false; ms.playbackState = 'playing'; });
        ms.setActionHandler('pause', () => { calls.push('pause'); paused = true; ms.playbackState = 'paused'; });
        ms.setActionHandler('nexttrack', () => calls.push('next'));
        ms.setActionHandler('seekto', d => { calls.push('seek:' + d.seekTime); time = d.seekTime; });
        </script></body></html>
        """
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.userContentController.addUserScript(WKUserScript(source: WebPlayer.hookScript, injectionTime: .atDocumentStart, forMainFrameOnly: true))
        let web = WKWebView(frame: NSRect(x: 0, y: 0, width: 320, height: 200), configuration: config)
        web.loadHTMLString(html, baseURL: URL(string: "https://music.yandex.kz/"))
        final class Box: @unchecked Sendable { var value: String?; var done = false }
        func js(_ script: String) -> String? {
            let box = Box()
            web.evaluateJavaScript(script) { value, _ in
                box.value = (value as? String) ?? (value as? NSNumber)?.stringValue
                box.done = true
            }
            let end = Date().addingTimeInterval(3)
            while !box.done, Date() < end { RunLoop.current.run(until: Date().addingTimeInterval(0.02)) }
            return box.value
        }
        func track() -> NowPlaying? { js(WebPlayer.pollScriptForTests).flatMap { WebPlayer.parse($0, service: .yandex) } }
        var playing: NowPlaying?
        for _ in 0..<40 {
            playing = track()
            if playing?.isPlaying == true { break }
            RunLoop.current.run(until: Date().addingTimeInterval(0.1))
        }
        let seen = playing?.title == "Әдемі" && playing?.artist == "Kairat Nurtas" && playing?.isPlaying == true && playing?.duration == 200 && playing?.position == 30
        let probePlaying = js(FastTabs.probeJS)?.hasPrefix("1\t") == true
        _ = js(WebPlayer.commandScript(.playPause))
        RunLoop.current.run(until: Date().addingTimeInterval(0.3))
        let paused = track()?.isPlaying == false && js("calls.join(',')")?.contains("pause") == true
        let probePaused = js(FastTabs.probeJS)?.hasPrefix("0\t") == true
        _ = js(WebPlayer.commandScript(.next))
        _ = js(WebPlayer.seekScript(1))
        _ = js(WebPlayer.commandScript(.playPause))
        RunLoop.current.run(until: Date().addingTimeInterval(0.3))
        let calls = js("calls.join(',')") ?? ""
        let resumed = track()
        let ok = seen && probePlaying && paused && probePaused && calls == "pause,next,seek:1,play" && resumed?.isPlaying == true && resumed?.position == 1
        if !ok { print("embedded: seen=\(seen) probe=\(probePlaying)/\(probePaused) paused=\(paused) calls=\(calls) track=\(String(describing: playing))") }
        _ = js(WebPlayer.commandScript(.playPause))
        return ok
    }

    private static func mediaSelfTest(renderTo directory: String) -> Bool {
        var failures: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failures.append(name) } }
        final class Flag { var done = false }
        func pump(_ flag: Flag, seconds: TimeInterval) {
            let end = Date().addingTimeInterval(seconds)
            while !flag.done, Date() < end { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        }
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("visor-media-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: tmp) }
        let suite = "com.beksultan.visor.snapshot.media"
        let defaults = UserDefaults(suiteName: suite) ?? .standard
        defaults.removePersistentDomain(forName: suite)
        let keychain = "com.beksultan.visor.selftest.chat"
        for provider in ChatProvider.allCases { SecretStore.delete(provider.keyAccount, service: keychain) }
        defer { for provider in ChatProvider.allCases { SecretStore.delete(provider.keyAccount, service: keychain) } }

        // Запросы и ответы моделей.
        let history = [ChatMessage(role: .user, text: "Привет"), ChatMessage(role: .assistant, text: "Здравствуйте"), ChatMessage(role: .user, text: "Как дела?")]
        let claude = ChatAPI.request(provider: .claude, key: "k1", messages: history)
        let claudeBody = (claude?.httpBody).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] }
        expect("запрос Claude", claude?.value(forHTTPHeaderField: "x-api-key") == "k1"
               && claude?.value(forHTTPHeaderField: "anthropic-version") != nil
               && claudeBody?["model"] as? String == "claude-sonnet-5-5"
               && (claudeBody?["messages"] as? [[String: Any]])?.count == 3)
        let gemini = ChatAPI.request(provider: .gemini, key: "k2", messages: history)
        let geminiBody = (gemini?.httpBody).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] }
        let geminiRoles = (geminiBody?["contents"] as? [[String: Any]])?.compactMap { $0["role"] as? String }
        expect("запрос Gemini", gemini?.value(forHTTPHeaderField: "x-goog-api-key") == "k2" && geminiRoles == ["user", "model", "user"]
               && gemini?.url?.absoluteString.contains("key=") == false)
        expect("ответы моделей",
               ChatAPI.parse(provider: .claude, data: Data(#"{"content":[{"type":"text","text":"Привет, "},{"type":"text","text":"мир"}]}"#.utf8)) == "Привет, мир"
               && ChatAPI.parse(provider: .gemini, data: Data(#"{"candidates":[{"content":{"parts":[{"text":"Да"}]}}]}"#.utf8)) == "Да"
               && ChatAPI.parse(provider: .claude, data: Data("{}".utf8)) == nil
               && ChatAPI.errorMessage(Data(#"{"error":{"message":"плохой ключ"}}"#.utf8)) == "плохой ключ")

        // Чат: ключ, хранение переписки, настоящий отказ по неверному ключу.
        let chat = ChatStore(directory: tmp, defaults: defaults, keychainService: keychain)
        expect("чат без ключа", !chat.hasKey)
        chat.saveKey("  bad-key  ")
        expect("ключ сохранён", chat.hasKey && SecretStore.get(ChatProvider.claude.keyAccount, service: keychain) == "bad-key")
        chat.preset(history, for: .gemini)
        chat.clear() // сохраняет переписку на диск (очищается только текущая модель)
        let reloaded = ChatStore(directory: tmp, defaults: defaults, keychainService: keychain)
        expect("переписка хранится", reloaded.conversations[.gemini]?.count == 3 && reloaded.hasKey)
        let flag = Flag()
        Task { await chat.send("Привет"); flag.done = true }
        pump(flag, seconds: 20)
        let offline = chat.error?.contains("Нет связи") == true
        expect("отказ по неверному ключу", flag.done && (offline || chat.error?.contains("не принял ключ") == true || chat.error?.contains("Claude:") == true))

        // Плеер.
        let nativeOutput = "Song\nArtist\nAlbum\n194.3\n12,5\nhttps://i.scdn.co/image/x\nplaying\n"
        let native = PlayerController.parseNative(nativeOutput, source: .spotify)
        expect("разбор плеера", native?.title == "Song" && native?.artist == "Artist" && native?.duration == 194.3
               && native?.position == 12.5 && native?.artworkURL?.host == "i.scdn.co" && native?.isPlaying == true
               && PlayerController.parseNative("S\nA\nB\n10\n1\n\npaused", source: .appleMusic)?.isPlaying == false
               && PlayerController.parseNative("S\nA\nB\n10\n1\n\npaused", source: .appleMusic)?.artworkURL == nil
               && PlayerController.parseNative("stopped", source: .spotify) == nil)
        let web = PlayerController.parseWeb("https://music.yandex.ru/album/1\tКак дела — Мот — слушать онлайн на Яндекс Музыке\n")
        expect("Яндекс Музыка во вкладке", web?.source.id == "web-yandex" && web?.title == "Как дела" && web?.artist == "Мот" && web?.isPlaying == nil
               && PlayerController.parseWeb("https://example.com\tHello\n") == nil
               && PlayerController.parseWeb("https://music.yandex.kz/\tЯндекс Музыка — собираем музыку и подкасты для вас\n") == nil)
        do {
            // Каждый с каждым: показывается тот, кто заиграл последним; пауза уступает живому.
            func np(_ source: MediaSource, _ title: String, _ playing: Bool?) -> NowPlaying {
                NowPlaying(source: source, title: title, artist: "a", album: "", duration: nil, position: nil, artworkURL: nil, isPlaying: playing, fetchedAt: Date())
            }
            let yt = WebService.all.first { $0.source.id == "web-ytmusic" }!.source
            let ya = WebService.all.first { $0.source.id == "web-yandex" }!.source
            var arb = SourceArbiter()
            let t = Date()
            arb.update([np(.spotify, "s", false), np(.appleMusic, "m", true)], webPolled: false, now: t)
            let first = arb.pick([np(.spotify, "s", false), np(.appleMusic, "m", true)])?.source.id == "music"
            // Вкладки опрошены впервые: не «заиграли», ничего не ставится на паузу.
            let quiet = arb.update([np(.spotify, "s", false), np(.appleMusic, "m", true), np(yt, "y", nil)], now: t + 5).isEmpty
            // Spotify включили: он новее Музыки.
            let s1 = [np(.spotify, "s", true), np(.appleMusic, "m", true), np(yt, "y", nil)]
            let startedS = arb.update(s1, now: t + 10) == ["spotify"]
            let spotifyWins = arb.pick(s1)?.source.id == "spotify"
            // Вкладка с неизвестным состоянием сменила заголовок: это не повод отнимать плеер у играющего Spotify.
            let s2 = [np(.spotify, "s", true), np(yt, "y2", nil)]
            let unknownQuiet = arb.update(s2, now: t + 20).isEmpty && arb.pick(s2)?.source.id == "spotify"
            // macOS сообщила, что заиграл Яндекс в браузере: он, и Spotify ставится на паузу.
            let s3 = [np(.spotify, "s", true), np(yt, "y2", nil), np(ya, "z", true)]
            let startedY = arb.update(s3, now: t + 30) == ["web-yandex"]
            let yaWins = arb.pick(s3)?.source.id == "web-yandex"
            // Один сорвавшийся опрос: Яндекс пропал и вернулся, но «заново заигравшим» не считается.
            arb.update([np(.spotify, "s", true)], now: t + 35)
            let noFlap = arb.update(s3, now: t + 40).isEmpty
            // Ничего не играет: показывается то, что macOS держит в «Сейчас играет», а не случайный.
            let idle = [np(.spotify, "s", false), np(ya, "z", false), np(yt, "y2", nil)]
            let currentWins = arb.pick(idle, current: "web-yandex")?.source.id == "web-yandex"
            // Spotify на паузе уступает играющему.
            let pausedLoses = arb.pick([np(.spotify, "s", false), np(ya, "z", true)])?.source.id == "web-yandex"
            // Всё на паузе: остаётся то, что играло последним (YouTube Music), даже если macOS держит в «Сейчас играет» Spotify.
            var last = SourceArbiter()
            let t0 = Date(timeIntervalSince1970: 100)
            last.update([], now: t0)
            last.update([np(.spotify, "s", true)], now: t0 + 5)
            last.update([np(.spotify, "s", false), np(yt, "y", true)], now: t0 + 10)
            let lastPlayed = last.pick([np(.spotify, "s", false), np(yt, "y", false)], current: MediaSource.spotify.id)?.source.id == yt.id
            // Вкладка на паузе с заголовком главной страницы не пропадает: песню называет сама вкладка.
            let pausedTab = PlayerController.parseWebAll("https://music.yandex.kz/\tЯндекс Музыка — собираем музыку и подкасты для вас\tUptown Funk\u{1F}Mark Ronson\u{1F}paused\n")
            let pausedTabKept = pausedTab.first.map { $0.source.id == "web-yandex" && $0.title == "Uptown Funk" && $0.artist == "Mark Ronson" && $0.isPlaying == false } ?? false
            // После перезапуска отметок нет: выигрывает сервис последней песни из истории, а не Spotify.
            let fresh = SourceArbiter()
            let fromHistory = fresh.pick([np(.spotify, "s", false), np(ya, "z", false)], last: ya.id)?.source.id == ya.id
            expect("на паузе остаётся последний сервис", lastPlayed && pausedTabKept && fromHistory)
            // Песни плейлиста: Spotify (подкаст пропускается), Музыка (номер это место в плейлисте), сайты.
            let spotifySongs = PlaylistLibrary.parseSpotifySongs(Data(#"{"items":[{"item":{"id":"a1","name":"Chicago","type":"track","artists":[{"name":"Michael Jackson"}]}},{"track":{"id":"e1","name":"Выпуск","type":"episode"}},{"item":null}],"next":"https://x"}"#.utf8))
            let appleSongs = PlaylistLibrary.parseAppleSongs("Cold Heart\nUptown Funk\n\u{1F}\nElton John\nMark Ronson\n")
            let webSongs = WebMusic.parseTracks(["items": [["id": 7, "title": "Chicago", "artist": "MJ"], ["id": "x", "title": ""]]])
            expect("песни плейлиста", spotifySongs?.hasNext == true && spotifySongs?.songs.count == 1 && spotifySongs?.songs.first?.artist == "Michael Jackson"
                   && appleSongs.count == 2 && appleSongs[1].id == "2" && appleSongs[1].artist == "Mark Ronson"
                   && webSongs.count == 1 && webSongs[0].id == "7")
            expect("после сна берётся свежий ответ Spotify", SpotifyConnect.cacheExpired(Date().addingTimeInterval(-3600))
                   && !SpotifyConnect.cacheExpired(Date().addingTimeInterval(-5)) && !SpotifyConnect.cacheExpired(nil))
            let thisMac = PlayerController.isThisMac("MacBook Pro — Beks", name: "MacBook Pro – Beks") && !PlayerController.isThisMac("iPhone", name: "MacBook Pro – Beks")
                && !PlayerController.isThisMac(nil, name: "x")
            expect("Spotify на этом Mac", thisMac)
            let release = Data(#"{"tag_name":"v0.1.13","draft":false,"prerelease":false,"html_url":"https://github.com/x/releases/v0.1.13","assets":[{"name":"Visor.zip"},{"name":"Visor-Windows-x64.zip"}]}"#.utf8)
            let windowsOnly = Data(#"{"tag_name":"v0.1.14","assets":[{"name":"Visor-Windows-x64.zip"}]}"#.utf8)
            let draft = Data(#"{"tag_name":"v0.2.0","draft":true,"assets":[{"name":"Visor.zip"}]}"#.utf8)
            let updatesOK = UpdateChecker.parse(release, asset: "Visor.zip")?.version == "0.1.13"
                && UpdateChecker.parse(windowsOnly, asset: "Visor.zip") == nil && UpdateChecker.parse(draft, asset: "Visor.zip") == nil
                && UpdateChecker.isNewer("0.1.10", than: "0.1.9") && UpdateChecker.isNewer("v0.2", than: "0.1.12")
                && !UpdateChecker.isNewer("0.1.12", than: "0.1.12") && !UpdateChecker.isNewer("0.1.9", than: "0.1.10")
                // Вопрос «Обновить?»: только когда вышла версия новее и его не отложили.
                && UpdateChecker.shouldPrompt(latest: "0.1.14", current: "0.1.13", postponed: false)
                && !UpdateChecker.shouldPrompt(latest: "0.1.14", current: "0.1.13", postponed: true)
                && !UpdateChecker.shouldPrompt(latest: "0.1.13", current: "0.1.13", postponed: false)
                && !UpdateChecker.shouldPrompt(latest: nil, current: "0.1.13", postponed: false)
            expect("проверка обновлений", updatesOK)
            let polled = FastTabs.parse("1\thttps://music.yandex.kz/\tCold Heart\n0\thttps://music.youtube.com/\t\nмусор\n")
            let fastOK = polled == [FastTabs.Tab(id: "https://music.yandex.kz/", url: "https://music.yandex.kz/", playing: true, song: "Cold Heart"),
                                    FastTabs.Tab(id: "https://music.youtube.com/", url: "https://music.youtube.com/", playing: false, song: "")]
                // Первый опрос: уже играющее не начало. Потом: с паузы и новая вкладка считаются, продолжающая играть нет.
                && FastTabs.started(polled, before: nil) == nil
                && FastTabs.started(polled, before: ["https://music.yandex.kz/": false, "https://music.youtube.com/": false])?.url == "https://music.yandex.kz/"
                && FastTabs.started(polled, before: ["https://music.youtube.com/": false])?.url == "https://music.yandex.kz/"
                && FastTabs.started(polled, before: ["https://music.yandex.kz/": true, "https://music.youtube.com/": false]) == nil
                && InProcessScripts.literal("a\"b\\c\nd") == "\"a\\\"b\\\\c d\""
            expect("быстрый опрос вкладок", fastOK)
            expect("кто заиграл последним", first && quiet && startedS && spotifyWins && unknownQuiet && startedY && yaWins && noFlap && currentWins && pausedLoses && lastPlayed)
            let sys = SystemNowPlaying.parse(#"{"bundle":"com.google.Chrome","pid":662,"title":"Can't Tell Me Nothing","artist":"Kanye West","duration":247.6,"elapsed":10,"rate":1,"timestamp":1000}"#,
                                             now: Date(timeIntervalSince1970: 1005))
            let sysOK = sys?.bundleID == "com.google.Chrome" && sys?.playing == true && sys?.title == "Can't Tell Me Nothing"
                && SystemNowPlaying.parse(#"{"pid":0}"#) == nil
                && SystemNowPlaying.parse(#"{"title":"x","rate":0}"#)?.playing == false
            let yaTab = WebService.all.first { $0.source.id == "web-yandex" }!.source
            let tabs: [(source: MediaSource?, title: String)] = [(nil, "Learn 95% of Hermes Agent - YouTube"), (yaTab, "Яндекс Музыка — собираем музыку и подкасты для вас")]
            let tabOK = PlayerController.tabSource(tabs, title: "Can't Tell Me Nothing")?.id == "web-yandex"
                && PlayerController.tabSource(tabs, title: "Learn 95% of Hermes Agent") == nil
                // Вкладка YouTube Music показывает другую песню, значит играет Яндекс, где песни в заголовке нет.
                && PlayerController.tabSource(tabs + [(yt, "Other - Artist - YouTube Music")], title: "Song")?.id == "web-yandex"
                && PlayerController.tabSource([(yaTab, "Ещё — Кто-то"), (yt, "Other - Artist - YouTube Music")], title: "Song") == nil
            var viaSystem = np(yaTab, "z", true)
            let plainTab = viaSystem.controllable == false && viaSystem.canSeek == false
            viaSystem = NowPlaying(source: yaTab, title: "z", artist: "a", album: "", duration: 200, position: 10, artworkURL: nil,
                                   isPlaying: true, fetchedAt: Date(), viaSystem: true)
            let buttons = plainTab && viaSystem.controllable && viaSystem.canSeek
            expect("«Сейчас играет» macOS", sysOK && tabOK && buttons)
            // Лайки и плейлисты сайтов: разбор ответа страницы и экранирование скрипта.
            let lists = WebMusic.parsePlaylists(["items": [["id": "1005", "name": "C", "count": 19, "contains": true, "editable": true],
                                                           ["id": "VLLM", "name": "Понравившиеся", "editable": false], ["name": "без номера"]]])
            let decodedOK: Bool = {
                if case .success = WebMusic.decode(#"{"ok":true,"r":{"liked":true}}"#),
                   case .failure(let f) = WebMusic.decode(#"{"ok":false,"e":"Войдите"}"#), f == .site("Войдите"),
                   case .failure = WebMusic.decode("") { return true }
                return false
            }()
            let webOK = lists.count == 2 && lists[0].contains == true && lists[0].count == 19 && lists[1].editable == false
                && decodedOK && WebMusic.jsString("a\"b\n") == #""a\"b\n""#
                && WebMusic.service(yaTab) == .yandex && WebMusic.service(.spotify) == nil
                && TrackActions.shared.supports(viaSystem)
            expect("лайки и плейлисты сайтов", webOK)
        }
        let t0 = Date()
        let running = NowPlaying(source: .spotify, title: "t", artist: "a", album: "", duration: 100, position: 10, artworkURL: nil, isPlaying: true, fetchedAt: t0)
        expect("позиция идёт сама", running.position(at: t0.addingTimeInterval(5)) == 15 && running.position(at: t0.addingTimeInterval(500)) == 100)
        expect("пауза стоит", NowPlaying(source: .spotify, title: "t", artist: "a", album: "", duration: 100, position: 10, artworkURL: nil, isPlaying: false, fetchedAt: t0)
            .position(at: t0.addingTimeInterval(5)) == 10)
        expect("таймлайн", SeekBar.seconds(at: 50, width: 200, duration: 100) == 25 && SeekBar.seconds(at: -5, width: 200, duration: 100) == 0
               && SeekBar.seconds(at: 900, width: 200, duration: 100) == 100 && SeekBar.format(125) == "2:05")
        // Перемотка: ползунок не откатывается, пока плеер ещё сообщает старую позицию.
        let seeker = PlayerController()
        seeker.nowPlaying = NowPlaying(source: .spotify, title: "t", artist: "a", album: "", duration: 200, position: 30,
                                       artworkURL: nil, isPlaying: false, fetchedAt: Date())
        let began = seeker.beginSeek(to: 120)
        let stale = NowPlaying(source: .spotify, title: "t", artist: "a", album: "", duration: 200, position: 30,
                               artworkURL: nil, isPlaying: false, fetchedAt: Date())
        let held = seeker.applySeekHold(to: stale)
        expect("перемотка применяется сразу", began?.app == "Spotify" && began?.target == 120 && seeker.nowPlaying?.position == 120)
        expect("старая позиция плеера отбрасывается", held?.position == 120)
        let confirmed = NowPlaying(source: .spotify, title: "t", artist: "a", album: "", duration: 200, position: 121,
                                   artworkURL: nil, isPlaying: false, fetchedAt: Date())
        expect("подтверждённая позиция принимается", seeker.applySeekHold(to: confirmed)?.position == 121
               && seeker.applySeekHold(to: stale)?.position == 30)
        seeker.nowPlaying = NowPlaying(source: .yandexApp, title: "t", artist: "a", album: "", duration: nil, position: nil,
                                       artworkURL: nil, isPlaying: nil, fetchedAt: Date())
        expect("перемотка недоступна без скриптов", seeker.beginSeek(to: 10) == nil)
        let deezerArtists = Data(#"{"data":[{"name":"Other","picture_medium":"https://a/1.jpg"},{"name":"Drake","picture_medium":"https://b/2.jpg"}]}"#.utf8)
        expect("Deezer", Deezer.parseArtistPicture(deezerArtists, name: "drake")?.host == "b"
               && Deezer.parseArtistPicture(deezerArtists, name: "Nobody") == nil
               && Deezer.parseTrackCover(Data(#"{"data":[{"album":{"cover_big":"https://c/3.jpg"}}]}"#.utf8))?.host == "c"
               && Deezer.primaryArtist("Drake, Future & Metro") == "Drake" && Deezer.primaryArtist("Мот") == "Мот")
        // Обложка: опросы во время загрузки её не обрывают и не запускают заново, неудача повторяется с паузой.
        var gate = ArtGate()
        let gateAt = Date(timeIntervalSince1970: 1000)
        let gateFirst = gate.begin("a", now: gateAt)
        let gateQuiet = (1...20).allSatisfy { !gate.begin("a", now: gateAt.addingTimeInterval(Double($0) * 0.2)) }
        gate.finish("a", complete: false, now: gateAt)
        let gateWaits = !gate.begin("a", now: gateAt.addingTimeInterval(1.9))
        let gateRetries = gate.begin("a", now: gateAt.addingTimeInterval(2.1))
        let gateNext = gate.begin("b", now: gateAt.addingTimeInterval(2.2))
        // Опоздавший итог прежней песни новой не касается.
        gate.finish("a", complete: true, now: gateAt.addingTimeInterval(3))
        gate.finish("b", complete: true, now: gateAt.addingTimeInterval(3))
        let gateDone = !gate.begin("b", now: gateAt.addingTimeInterval(9000)) && gate.key == "b"
        expect("опросы не обрывают загрузку обложки", gateFirst && gateQuiet && gateWaits && gateRetries && gateNext && gateDone)
        let artLine = #"{"title":"Runaway","artwork":"AQID"}"#
        let artHits = [SearchHit(id: "1", title: "Runaway", artist: "Другой", album: "", coverURL: URL(string: "https://i/x/60x60bb.jpg"), origin: .apple),
                       SearchHit(id: "2", title: "Runaway (feat. Pusha T)", artist: "Kanye West", album: "", coverURL: URL(string: "https://i/y/60x60bb.jpg"), origin: .apple)]
        expect("обложка от macOS и из iTunes только у той же песни", SystemNowPlaying.parseArtwork(artLine, title: "runaway ") == Data([1, 2, 3])
               && SystemNowPlaying.parseArtwork(artLine, title: "Stronger") == nil && SystemNowPlaying.parseArtwork(#"{"title":"Runaway"}"#, title: "Runaway") == nil
               && ITunesSearch.cover(in: artHits, title: "Runaway", artist: "Kanye West")?.absoluteString == "https://i/y/600x600bb.jpg"
               && ITunesSearch.cover(in: artHits, title: "Stronger", artist: "Kanye West") == nil)
        let livePlayer = PlayerController()
        let playerFlag = Flag()
        Task {
            await livePlayer.refresh()
            // Обложка и фото грузятся отдельной задачей: ждём, пока появятся.
            for _ in 0..<100 where livePlayer.nowPlaying != nil && (livePlayer.cover == nil || livePlayer.avatar == nil) {
                try? await Task.sleep(for: .milliseconds(100))
            }
            playerFlag.done = true
        }
        pump(playerFlag, seconds: 40)
        let liveTrack = livePlayer.nowPlaying.map { "\($0.source.name): \($0.title) — \($0.artist), обложка \(livePlayer.cover != nil), фото \(livePlayer.avatar != nil), значок \(livePlayer.sourceIcon != nil)" } ?? "ничего не играет"

        // Заметки.
        let notes = NotesStore(directory: tmp)
        let first = notes.add("Первая\nвторая строка")
        let second = notes.add("Вторая")
        notes.update(first.id, body: "Первая, исправлена")
        notes.togglePin(second.id)
        expect("заметки", notes.ordered.first?.id == second.id && notes.note(first.id)?.title == "Первая, исправлена" && Note(id: UUID(), body: " \n ", pinned: false, updated: Date()).title == "Пустая заметка")
        let notesAgain = NotesStore(directory: tmp)
        expect("заметки хранятся", notesAgain.notes.count == 2 && notesAgain.notes.contains { $0.pinned })
        notesAgain.delete(first.id)
        expect("удаление заметки", notesAgain.notes.count == 1)

        // Телесуфлёр.
        let prompter = TeleprompterStore(defaults: defaults)
        prompter.text = "строка"
        prompter.speed = 50
        prompter.contentHeight = 80
        prompter.start()
        prompter.advance(by: 1)
        let afterSecond = prompter.offset
        prompter.advance(by: 5)
        expect("телесуфлёр", afterSecond == 50 && prompter.offset == 80 && !prompter.isRunning
               && TeleprompterStore(defaults: defaults).text == "строка" && TeleprompterStore(defaults: defaults).speed == 50)
        prompter.rewind()
        expect("перемотка", prompter.offset == 0)
        expect("диктовка выключена", Dictation.shared.state == .idle)

        // Вид.
        let model = IslandModel(defaults: defaults)
        func frame<V: View>(_ view: V) -> some View {
            view.padding(14).frame(width: 860, height: 380, alignment: .top).background(Color.black)
        }
        let shown = ChatStore(directory: tmp.appendingPathComponent("view"), defaults: defaults, keychainService: keychain)
        shown.preset([
            ChatMessage(role: .user, text: "Объясни, чем отличается процесс от потока"),
            ChatMessage(role: .assistant, text: "Процесс это программа в памяти со своим адресным пространством. Поток это цепочка команд внутри процесса, потоки делят память процесса."),
            ChatMessage(role: .user, text: "А где это нужно на практике?"),
        ], for: .claude)
        save(frame(ChatPage(model: model, store: shown)), to: directory + "/chat.png")
        shown.provider = .gemini
        save(frame(ChatPage(model: model, store: shown)), to: directory + "/chat-key.png")

        let player = PlayerController()
        player.nowPlaying = NowPlaying(source: .spotify, title: "What Did I Miss?", artist: "Drake", album: "ICEMAN", duration: 194.3,
                                       position: 151, artworkURL: nil, isPlaying: true, fetchedAt: Date())
        player.cover = livePlayer.cover
        player.avatar = livePlayer.avatar
        player.sourceIcon = livePlayer.sourceIcon
        let sample = TeleprompterStore(defaults: UserDefaults(suiteName: suite + ".view") ?? .standard)
        sample.text = "Добрый день. Сегодня я расскажу, как устроен остров в вырезе экрана и почему он нужен.\n\nПервое: он показывает состояние агентов. Второе: он всегда под рукой."
        let shownNotes = NotesStore(directory: tmp.appendingPathComponent("notes-view"))
        shownNotes.add("План на неделю\n— докрутить Dev\n— сделать подпись")
        shownNotes.add("Идеи для сайта")
        save(frame(MediaPage(model: model, player: player, teleprompter: sample, notes: shownNotes)), to: directory + "/media-player.png")
        let apple = PlayerController()
        apple.nowPlaying = NowPlaying(source: .appleMusic, title: "Midnight City", artist: "M83", album: "Hurry Up, We're Dreaming", duration: 243,
                                      position: 40, artworkURL: nil, isPlaying: false, fetchedAt: Date())
        save(frame(MediaPage(model: model, player: apple, teleprompter: sample, notes: shownNotes)), to: directory + "/media-player-apple.png")
        apple.showCover = true
        save(frame(MediaPage(model: model, player: apple, teleprompter: sample, notes: shownNotes)), to: directory + "/media-cover-apple.png")
        apple.showCover = false
        // Приложение, сайт и плитка выбора описаны отдельно: цвет у всех трёх один.
        let appleSources = [MediaSource.appleMusic] + WebService.all.filter { $0.source.id == "web-apple" }.map(\.source)
        expect("Apple Music чёрно-белый: приложение, сайт и плитка",
               appleSources.count == 2 && appleSources.allSatisfy { $0.tint == 0xFFFFFF && $0.darkGlyph }
               && MusicApp.all.first { $0.id == "music" }?.tint == 0xFFFFFF)
        let yandex = PlayerController()
        yandex.nowPlaying = PlayerController.parseWeb("https://music.yandex.ru/album/1\tКак дела — Мот — слушать онлайн на Яндекс Музыке\n")
        save(frame(MediaPage(model: model, player: yandex, teleprompter: sample, notes: shownNotes)), to: directory + "/media-player-yandex.png")
        save(frame(MediaPage(model: model, player: PlayerController(), teleprompter: sample, notes: shownNotes)), to: directory + "/media-player-idle.png")
        save(frame(MediaPage(model: model, player: player, teleprompter: sample, notes: shownNotes, start: .teleprompter)), to: directory + "/media-teleprompter.png")
        // Песня на весь экран: обложка слева, справа три строки текста вокруг звучащей.
        let sung = LRC.parse("[02:20.00]Yeah, I been on my way\n[02:26.00]Tell me what did I miss\n[02:31.50]All of the things that I said\n[02:36.00]I would never forget")
        let window = LyricWindow.rows(sung, active: LRC.activeIndex(sung, at: 151))
        expect("песня на весь экран: строки вокруг звучащей",
               window.map(\.offset) == [-2, -1, 0, 1, 2] && window[2].text == "Tell me what did I miss" && window[1].text == "Yeah, I been on my way"
               && LyricWindow.rows(sung, active: nil).first == LyricWindow.Row(index: -1, offset: 0, text: "♪")
               && FullscreenPlayerView.clock(187.9) == "3:07")
        expect("микрофон: музыка стихает и возвращается",
               MicWatch.action(micOn: true, playingHere: true, pausedByUs: false, enabled: true) == .fadeOut
               && MicWatch.action(micOn: true, playingHere: false, pausedByUs: false, enabled: true) == MicWatch.Action.none
               && MicWatch.action(micOn: false, playingHere: false, pausedByUs: true, enabled: true) == .resume
               && MicWatch.action(micOn: true, playingHere: true, pausedByUs: false, enabled: false) == MicWatch.Action.none)
        let fullLyrics = LyricsStore()
        fullLyrics.lines = sung
        fullLyrics.state = .found
        save(FullscreenPlayerView(player: player, lyrics: fullLyrics, onClose: {}, fetchLyrics: false).frame(width: 1512, height: 982),
             to: directory + "/media-fullscreen.png")
        // Караоке: часть слов строки уже спета (жирные и белые), остальные обычные; длинная строка в два ряда.
        for (name, line) in [("media-karaoke", "Фонари плывут, как рыбы в темноте"),
                             ("media-karaoke-long", "Мы едем молча, нам ещё полтора перегона до конечной, и музыка одна на двоих")] {
            let karaoke = LyricsStore()
            karaoke.lines = LRC.parse("[02:20.00]Город засыпает за окном вагона\n[02:29.80]\(line)\n[02:36.00]Дыши со мной, дыши\n[02:40.00]")
            karaoke.state = .found
            save(FullscreenPlayerView(player: player, lyrics: karaoke, onClose: {}, fetchLyrics: false).frame(width: 1512, height: 982),
                 to: directory + "/\(name).png")
        }
        // Выбранный кнопкой сервис ещё молчит: плеер ждёт его и не показывает прежний на паузе.
        let waiting = PlayerController()
        waiting.preferredApp = "yandex"
        expect("выбранный сервис ждёт своей песни", waiting.waitingApp?.id == "yandex" && player.waitingApp == nil)
        save(frame(MediaPage(model: model, player: waiting, teleprompter: sample, notes: shownNotes, start: .player)), to: directory + "/media-player-waiting.png")
        expect("окно Visor: звук вне страницы и кнопки сайта", embeddedPlayerSelfTest())
        // Приложение Яндекс Музыки: после паузы в нём плеер остаётся на Яндексе, а не уходит на Spotify на паузе.
        let stub = NowPlaying(source: .yandexApp, title: MediaSource.yandexApp.name, artist: "нет названия", album: "", duration: nil, position: nil,
                              artworkURL: nil, isPlaying: nil, fetchedAt: Date())
        func yaApp(_ playing: Bool) -> NowPlaying {
            NowPlaying(source: .yandexApp, title: "Әдемі", artist: "Kairat Nurtas", album: "", duration: 180, position: 5, artworkURL: nil,
                       isPlaying: playing, fetchedAt: Date(), viaSystem: true)
        }
        let spotifyPaused = NowPlaying(source: .spotify, title: "Stronger", artist: "Kanye West", album: "", duration: 300, position: 28,
                                       artworkURL: nil, isPlaying: false, fetchedAt: Date())
        var yaArbiter = SourceArbiter()
        let base = Date()
        yaArbiter.update([spotifyPaused], now: base)
        let yaStarted = yaArbiter.update([spotifyPaused, yaApp(true)], now: base.addingTimeInterval(5))
        yaArbiter.update([spotifyPaused, yaApp(false)], now: base.addingTimeInterval(10))
        expect("Яндекс Музыка (приложение) на паузе не уступает Spotify на паузе",
               PlayerController.isYandexStub(stub) && !PlayerController.isYandexStub(yaApp(true))
               && yaStarted == ["yandex-app"] && yaArbiter.pick([spotifyPaused, yaApp(false)])?.source.id == "yandex-app")
        // Стрелки сдвига текста в шапке текста песни: без поправки и с поправкой +0,5 с.
        if let track = player.nowPlaying {
            let nudgeSuite = "com.beksultan.visor.snapshot.nudge"
            UserDefaults(suiteName: nudgeSuite)?.removePersistentDomain(forName: nudgeSuite)
            let nudgeSync = LyricsSync(defaults: UserDefaults(suiteName: nudgeSuite) ?? .standard)
            let plain = LyricsNudge(track: track, sync: nudgeSync).padding(14).background(Color.black)
            save(plain, to: directory + "/media-lyrics-nudge.png")
            nudgeSync.nudge(track, by: 0.5)
            save(LyricsNudge(track: track, sync: nudgeSync).padding(14).background(Color.black), to: directory + "/media-lyrics-nudge-set.png")
            UserDefaults(suiteName: nudgeSuite)?.removePersistentDomain(forName: nudgeSuite)
        }
        save(frame(MediaPage(model: model, player: player, teleprompter: sample, notes: shownNotes, start: .notes)), to: directory + "/media-notes.png")
        // Поиск в плеере: разбор ответов Spotify и iTunes, история, поиск по тексту, адреса сайтов.
        let spotifyJSON = #"{"tracks":{"items":[{"name":"Moonlight","uri":"spotify:track:abc","artists":[{"name":"Kali Uchis"},{"name":"X"}],"album":{"name":"Isolation","images":[{"url":"https://i/640"},{"url":"https://i/300"}]}}]}}"#
        let spotifyHits = SpotifySearch.parse(Data(spotifyJSON.utf8))
        expect("поиск Spotify: разбор", spotifyHits.count == 1 && spotifyHits[0].artist == "Kali Uchis, X" && spotifyHits[0].uri == "spotify:track:abc" && spotifyHits[0].coverURL?.absoluteString == "https://i/300")
        let tokenParsed = SpotifySearch.parseToken(Data(#"{"access_token":"t","expires_in":3600}"#.utf8))
        expect("поиск Spotify: токен", tokenParsed?.token == "t" && tokenParsed?.lifetime == 3600)
        let tokenBody = SpotifySearch.tokenRequest(id: "id", secret: "sec")
        expect("поиск Spotify: запрос ключа", tokenBody.value(forHTTPHeaderField: "Authorization") == "Basic aWQ6c2Vj" && tokenBody.httpMethod == "POST")
        let appleHits = ITunesSearch.parse(Data(#"{"results":[{"trackId":1,"trackName":"Moonlight","artistName":"Ariana","collectionName":"Album","artworkUrl60":"https://i/60","trackViewUrl":"https://music.apple.com/x"}]}"#.utf8))
        expect("поиск Apple Music: разбор", appleHits.count == 1 && appleHits[0].origin == .apple && appleHits[0].pageURL != nil)
        let historyFile = tmp.appendingPathComponent("history.json")
        let devicesParsed = SpotifyDevice.parse(Data(#"{"devices":[{"id":"d1","name":"iPhone","type":"Smartphone","is_active":false},{"id":"d2","name":"Mac","type":"Computer","is_active":true}]}"#.utf8))
        expect("Spotify Connect: устройства", devicesParsed.count == 2 && devicesParsed[0].isPhone && devicesParsed[1].isActive)
        let verifierValue = SpotifyConnect.verifier()
        expect("Spotify Connect: PKCE", verifierValue.count >= 43 && !SpotifyConnect.challenge(verifierValue).contains("=")
               && SpotifyConnect.challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM")
        let callback = SpotifyConnect.parseCallback("GET /callback?code=abc&state=xyz HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n")
        expect("Spotify Connect: ответ входа", callback.code == "abc" && callback.state == "xyz")
        let heard = ListeningHistory(file: historyFile)
        heard.record(NowPlaying(source: .spotify, title: "Honeypie", artist: "JAWNY", album: "For Abby", duration: 135, position: 5,
                                  artworkURL: nil, isPlaying: true, fetchedAt: Date()), fetchLyrics: false)
        heard.setLyrics([LyricLine(time: nil, text: "Sweet as honeypie"), LyricLine(time: nil, text: "Moonlight on my face")], for: "Honeypie|JAWNY")
        expect("история: по названию", heard.search("honey").first?.origin == .history)
        expect("история: по строчке из текста", heard.search("MOONLIGHT").first?.origin == .lyrics && heard.search("moonlight").first?.snippet == "Moonlight on my face")
        expect("история: сохранена в файл", ListeningHistory(file: historyFile).entries.first?.lyrics?.contains("honeypie") == true)
        expect("поиск: адрес Яндекс Музыки", MusicSearchModel.webSearchURL(sourceID: "web-yandex", query: "лунный свет")?.absoluteString == "https://music.yandex.ru/search?text=%D0%BB%D1%83%D0%BD%D0%BD%D1%8B%D0%B9%20%D1%81%D0%B2%D0%B5%D1%82")
        expect("поиск: кавычки в AppleScript", MusicSearchModel.quoted("a\"b\\c") == "\"a\\\"b\\\\c\"")
        let searchModel = MusicSearchModel(history: heard)
        let siteTabs = SiteWatcher.parse("true\thttps://www.youtube.com/watch?v=abc\t(3) Как собрать клавиатуру - YouTube\nfalse\thttps://music.youtube.com/watch?v=zzz\tSong\ntrue\thttps://www.tiktok.com/foryou\tTikTok - Make Your Day\n")
        expect("сайты: разбор вкладок, YouTube Music не берётся",
               siteTabs.count == 2 && siteTabs[0].title == "Как собрать клавиатуру" && siteTabs[0].key == "YouTube:abc" && siteTabs[1].title == "TikTok")
        let watcher = SiteWatcher()
        var announced = 0
        watcher.onNew = { announced += 1 }
        watcher.apply(siteTabs)
        let quietAtStart = announced == 0 && watcher.current?.service == "YouTube"
        watcher.apply(siteTabs + SiteWatcher.parse("true\thttps://www.instagram.com/reel/x\tInstagram\n"))
        let announcedNew = announced == 1 && watcher.current?.service == "Instagram"
        watcher.apply(siteTabs + SiteWatcher.parse("true\thttps://www.instagram.com/reel/y\tInstagram\n"))
        expect("сайты: при запуске молчит, новая вкладка выходит первой, прокрутка ленты не новая",
               quietAtStart && announcedNew && announced == 1)
        searchModel.query = "moonlight"
        searchModel.hits = spotifyHits + appleHits + heard.search("moonlight")
        searchModel.spotifyConnected = true
        expect("поиск: список открыт", searchModel.isOpen)
        let count = searchModel.hits.count
        searchModel.moveSelection(1)
        let movedDown = searchModel.selected == 0
        searchModel.moveSelection(-1)
        let wrapped = searchModel.selected == count - 1
        searchModel.update("moon")
        expect("поиск: стрелки идут по кругу и сбрасываются при вводе", movedDown && wrapped && searchModel.selected == nil)
        searchModel.query = "moonlight"
        searchModel.hits = spotifyHits + appleHits + heard.search("moonlight")
        save(frame(MediaPage(model: model, player: player, teleprompter: sample, notes: shownNotes, search: searchModel, start: .player)), to: directory + "/media-search.png")
        searchModel.clear()
        player.showCover = true
        save(frame(MediaPage(model: model, player: player, teleprompter: sample, notes: shownNotes, search: searchModel, start: .player)), to: directory + "/media-cover.png")
        player.showCover = false
        defaults.removePersistentDomain(forName: suite)
        defaults.removePersistentDomain(forName: suite + ".view")

        print("media:\(failures.isEmpty ? "все проверки" : "провалены:\n  " + failures.joined(separator: "\n  ")); ответ чата: \(chat.error ?? "нет ошибки"); плеер: \(liveTrack)")
        return failures.isEmpty
    }

    /// Сессии по файлам процессов: находятся без событий хуков, уходят вместе с процессом, хуки главнее.
    private static func sessionFilesSelfTest() -> Bool {
        var failures: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failures.append(name) } }

        let sample = Data(#"{"pid":4242,"sessionId":"abc-1","cwd":"/tmp/proj","name":"visor project","status":"busy","updatedAt":1793641742554}"#.utf8)
        let entry = ClaudeSessionFiles.parse(sample)
        expect("разбор файла сессии", entry?.pid == 4242 && entry?.sessionID == "abc-1" && entry?.name == "visor project"
               && entry?.status == "busy" && abs((entry?.updated.timeIntervalSince1970 ?? 0) - 1793641742.554) < 0.01
               && ClaudeSessionFiles.parse(Data("{}".utf8)) == nil)

        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("visor-sessions-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: tmp) }
        try? FileManager.default.createDirectory(at: tmp, withIntermediateDirectories: true)
        try? sample.write(to: tmp.appendingPathComponent("4242.json"))
        try? Data(#"{"pid":999,"sessionId":"dead-1","cwd":"/x","status":"idle"}"#.utf8).write(to: tmp.appendingPathComponent("999.json"))
        try? Data("секрет".utf8).write(to: tmp.appendingPathComponent("4242.abc.key"))
        let scanned = ClaudeSessionFiles.scan(in: tmp, isAlive: { $0 == 4242 })
        expect("сканирование файлов", scanned.map(\.sessionID) == ["abc-1"])

        let center = AgentCenter.shared
        center.clearForSnapshot()
        let busy = ClaudeSessionEntry(pid: 1, sessionID: "s1", cwd: "/tmp/a", name: "первая", status: "busy", updated: Date())
        let idle = ClaudeSessionEntry(pid: 2, sessionID: "s2", cwd: "/tmp/b", name: "вторая", status: "idle", updated: Date().addingTimeInterval(-3600))
        center.rescanSessions([busy, idle])
        expect("сессии найдены без хуков", center.sessions.count == 2 && center.sessions["claude:s1"]?.state == .working
               && center.sessions["claude:s2"]?.state == .done && center.sessions["claude:s1"]?.project == "первая")
        expect("ни звука, ни карточки", center.permissions.isEmpty)
        center.rescanSessions([ClaudeSessionEntry(pid: 1, sessionID: "s1", cwd: "/tmp/a", name: "первая", status: "idle", updated: Date())])
        expect("статус обновился, ушедшая убрана", center.sessions.count == 1 && center.sessions["claude:s1"]?.state == .done)

        // Событие хука делает сессию «своей»: файл больше не перебивает её состояние.
        let json = #"{"hook_event_name":"UserPromptSubmit","session_id":"s1","cwd":"/tmp/a"}"#
        center.handle(HookRequest(agent: "claude", body: Data(json.utf8), reply: HookReply(fd: -1)))
        center.rescanSessions([ClaudeSessionEntry(pid: 1, sessionID: "s1", cwd: "/tmp/a", name: "первая", status: "idle", updated: Date())])
        expect("хуки главнее файла", center.sessions["claude:s1"]?.state == .working && center.sessions["claude:s1"]?.discovered == false)
        center.rescanSessions([])
        expect("сессия хуков не пропадает при скане", center.sessions["claude:s1"] != nil)
        center.clearForSnapshot()

        let live = ClaudeSessionFiles.scan()
        print("sessions: \(failures.isEmpty ? "все проверки" : "провалены:\n  " + failures.joined(separator: "\n  ")); живых сессий Claude Code на этом Mac: \(live.count) (\(live.map(\.name).joined(separator: ", ")))")
        return failures.isEmpty
    }

    /// Клавиши острова: вкладки по стрелкам и цифрам, разделы, пробел в плеере, Esc.
    private static func keysSelfTest(renderTo directory: String) -> Bool {
        var failures: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failures.append(name) } }
        func key(_ code: UInt16, _ flags: NSEvent.ModifierFlags = []) -> NSEvent {
            NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: 0, context: nil,
                             characters: "", charactersIgnoringModifiers: "", isARepeat: false, keyCode: code)!
        }
        let suite = "com.beksultan.visor.snapshot.keys"
        let defaults = UserDefaults(suiteName: suite) ?? .standard
        defaults.removePersistentDomain(forName: suite)
        let model = IslandModel(defaults: defaults)
        var closed = 0
        func press(_ code: UInt16, _ flags: NSEvent.ModifierFlags = []) -> Bool {
            IslandKeys.handle(key(code, flags), model: model) { closed += 1 }
        }
        let tabs = model.visibleTabs
        expect("стрелка вправо", press(124) && model.tab == tabs[1])
        expect("стрелка влево", press(123) && model.tab == tabs[0])
        expect("влево с первой уходит на последнюю", press(123) && model.tab == tabs[tabs.count - 1])
        expect("цифра 3", press(20) && model.tab == tabs[2])
        expect("цифра больше числа вкладок", !press(25) || tabs.count >= 9)

        model.select(.time)
        let before = TimeStore.shared.sub
        expect("стрелка вниз листает раздел", press(125) && TimeStore.shared.sub != before)
        TimeStore.shared.sub = .pomodoro
        model.select(.media)
        model.mediaSub = .player
        expect("вниз в медиа", press(125) && model.mediaSub == .web)
        model.mediaSub = .player
        expect("пробел в плеере обрабатывается", press(49))

        model.select(.agents)
        expect("пробел на агентах не трогается", !press(49))
        expect("запятая открывает настройки", press(43) && model.page == .settings)
        expect("стрелка в настройках листает раздел", press(124) && model.settingsTab != .general)
        expect("Esc закрывает страницу, а не остров", press(53) && model.page == nil && closed == 0)
        expect("Esc сворачивает остров", press(53) && closed == 1)
        expect("вопрос открывает памятку", press(44, .shift) && model.page == .settings && model.settingsTab == .keys)
        defaults.removePersistentDomain(forName: suite)

        // Перетаскивание вкладок: взятая едет за курсором, соседи расступаются, порядок пишется при отпускании.
        let drag = ReorderDrag()
        let four: [IslandTab] = [.agents, .chat, .time, .plans]
        drag.frames = Dictionary(uniqueKeysWithValues: four.enumerated().map { ($1, CGRect(x: CGFloat($0) * 40, y: 0, width: 40, height: 30)) })
        drag.begin(.chat, order: four, axis: .horizontal, spacing: 0)
        drag.move(translation: 85)
        expect("вкладка едет за курсором", drag.dragging == .chat && drag.shift(for: .chat) == 85)
        expect("соседи расступаются", drag.shift(for: .time) == -40 && drag.shift(for: .plans) == -40 && drag.shift(for: .agents) == 0)
        drag.move(translation: -50)
        expect("назад к началу", drag.shift(for: .agents) == 40 && drag.shift(for: .time) == 0)
        let moved = drag.finish()
        expect("порядок записывается при отпускании", moved?.tab == .chat && moved?.onto == .agents && drag.dragging == nil)
        drag.begin(.time, order: four, axis: .horizontal, spacing: 0)
        drag.move(translation: 6)
        expect("лёгкое движение ничего не меняет", drag.finish() == nil)

        // Таблетки у выреза: музыка играет и на паузе, длинное название обрезается.
        let pills = IslandModel(defaults: UserDefaults(suiteName: suite + ".pills") ?? .standard)
        let width = IslandLayout.leftWing + 179 + IslandLayout.rightWing
        for (name, title, playing) in [("music", "What Did I Miss?", true), ("music-long", "Очень длинное название трека, которое не поместится", false)] {
            PlayerController.shared.nowPlaying = NowPlaying(source: .spotify, title: title, artist: "Drake", album: "", duration: 200,
                                                           position: 10, artworkURL: nil, isPlaying: playing, fetchedAt: Date())
            pills.rotation = pills.capsuleItems.firstIndex(of: .music) ?? 0
            save(ClosedIsland(model: pills, notchWidth: 179, rowHeight: 32).frame(width: width, height: 32), to: directory + "/closed-\(name).png")
        }
        expect("таблетка музыки в ротации", pills.capsuleItems.contains(.music))
        PlayerController.shared.nowPlaying = nil
        expect("без музыки таблетки нет", !pills.capsuleItems.contains(.music))
        UserDefaults(suiteName: suite + ".pills")?.removePersistentDomain(forName: suite + ".pills")

        print("keys: \(failures.isEmpty ? "все проверки" : "провалены:\n  " + failures.joined(separator: "\n  "))")
        return failures.isEmpty
    }

    /// Тексты песен (разбор LRC, выбор строки). Сеть не нужна.
    private static func lyricsSelfTest() -> Bool {
        var failures: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failures.append(name) } }

        let lrc = "[ar:Тест]\n[00:12.50] Первая\n[00:20.00][01:05.25] Припев\n[00:30.00]\nмусор"
        let lines = LRC.parse(lrc)
        expect("LRC разбор", lines.count == 4 && lines[0].text == "Первая" && lines[0].time == 12.5 && lines[3].time == 65.25)
        expect("LRC строка", LRC.activeIndex(lines, at: 5) == nil && LRC.activeIndex(lines, at: 13) == 0
               && LRC.activeIndex(lines, at: 25) == 1 && LRC.activeIndex(lines, at: 31) == 2 && LRC.activeIndex(lines, at: 400) == 3)
        expect("LRC без времени", LRC.activeIndex(LRC.plain("а\nб"), at: 10) == nil && LRC.plain("а\nб").count == 2)
        // Строка загорается по тому, что слышно: Bluetooth-наушники и поправка песни сдвигают её позже.
        expect("текст не спешит",
               LRC.activeIndex(lines, at: 12.4) == nil && LRC.activeIndex(lines, at: 12.46) == 0
               && LRC.activeIndex(lines, at: LyricsSync.heard(12.6, bluetooth: true, offset: 0)) == nil
               && LRC.activeIndex(lines, at: LyricsSync.heard(12.7, bluetooth: true, offset: 0)) == 0
               && LRC.activeIndex(lines, at: LyricsSync.heard(13, bluetooth: false, offset: 0.75)) == nil
               && LyricsSync.heard(10, bluetooth: false, offset: -0.5) == 10.5)
        let syncSuite = "com.beksultan.visor.snapshot.lyrics-sync"
        UserDefaults(suiteName: syncSuite)?.removePersistentDomain(forName: syncSuite)
        let syncDefaults = UserDefaults(suiteName: syncSuite) ?? .standard
        let syncStore = LyricsSync(defaults: syncDefaults)
        let song = NowPlaying(source: .spotify, title: "Popular", artist: "The Weeknd", album: "", duration: 215, position: 10,
                              artworkURL: nil, isPlaying: false, fetchedAt: Date())
        let other = NowPlaying(source: .spotify, title: "Other", artist: "X", album: "", duration: 200, position: 10,
                               artworkURL: nil, isPlaying: false, fetchedAt: Date())
        syncStore.nudge(song, by: LyricsSync.step)
        syncStore.nudge(song, by: LyricsSync.step)
        let saved = LyricsSync(defaults: syncDefaults).offset(for: song)
        syncStore.reset(song)
        expect("сдвиг текста только для своей песни",
               saved == 0.5 && syncStore.offset(for: other) == 0 && syncStore.offset(for: song) == 0
               && syncDefaults.dictionary(forKey: LyricsSync.key)?.isEmpty == true
               && LyricsSync.nudged(4.9, by: 0.25) == 5 && LyricsSync.nudged(-5, by: -0.25) == -5 && LyricsSync.nudged(0.1, by: 0.25) == 0.25)
        syncDefaults.removePersistentDomain(forName: syncSuite)
        karaokeSelfTest(expect)
        // Точное совпадение без таймингов не мешает взять близкий вариант с таймингами (так было у «Кинолента — Basta»).
        let plainExact: [String: Any] = ["plainLyrics": "строка", "duration": 263.0]
        let syncedLive: [String: Any] = ["trackName": "Кинолента - Live", "artistName": "Basta", "syncedLyrics": "[00:05.00] строка", "duration": 261.0]
        let syncedFar: [String: Any] = ["trackName": "Кинолента", "artistName": "Basta", "syncedLyrics": "[00:05.00] далеко", "duration": 400.0]
        let otherSong: [String: Any] = ["trackName": "Другая песня", "artistName": "Другой артист", "syncedLyrics": "[00:05.00] чужая", "duration": 263.0]
        func choose(_ exact: [String: Any]?, _ list: [[String: Any]]) -> [LyricLine]? {
            LyricsStore.choose(exact: exact, candidates: list, duration: 263.3, title: "Кинолента", artist: "Basta")
        }
        expect("текст: тайминги важнее точного совпадения без них",
               choose(plainExact, [syncedLive])?.first?.time == 5 && choose(plainExact, [syncedFar])?.first?.time == nil
               && choose(nil, []) == nil)
        expect("текст: чужая песня той же длины не берётся", choose(nil, [otherSong]) == nil && choose(plainExact, [otherSong])?.first?.time == nil)
        expect("текст: сравнение названий без скобок и feat",
               LyricsStore.fold("Blinding Lights (feat. X) - Remastered 2020") == "blindinglights"
               && LyricsStore.sameSong(["trackName": "Blinding Lights", "artistName": "The Weeknd"], title: "Blinding Lights - Remastered", artist: "The Weeknd, Daft Punk"))
        let nativeLines = "Headlines\nDrake\nTake Care\n236.0\n12.5\nhttps://example.com/c.jpg\nplaying\nspotify:track:ABC123"
        expect("лайк: номер песни из Spotify и из восьмой строки скрипта",
               SpotifyID.from("spotify:track:ABC123") == "ABC123" && SpotifyID.from("spotify:episode:ABC123") == nil
               && SpotifyID.from("spotify:local:a:b:c") == nil && SpotifyID.from("") == nil
               && PlayerController.parseNative(nativeLines, source: .spotify)?.trackID == "ABC123"
               && PlayerController.parseNative(String(nativeLines.dropLast(21)), source: .appleMusic)?.trackID == nil)
        let loginURL = SpotifyConnect.authorizeURL(clientID: "abc", challenge: "xyz", state: "st")?.absoluteString ?? ""
        expect("вход: окно согласия всегда и права на лайки и плейлисты",
               loginURL.contains("show_dialog=true") && loginURL.contains("user-library-modify") && loginURL.contains("playlist-modify-private")
               && SpotifyConnect.errorMessage(Data(#"{"error":{"status":403,"message":"Insufficient client scope"}}"#.utf8)) == "Insufficient client scope"
               && SpotifyConnect.errorMessage(Data("{}".utf8)) == nil)
        // Песня с телефона: ответ GET /me/player.
        let playback = Data(#"{"device":{"name":"iPhone Beka"},"is_playing":true,"progress_ms":42000,"currently_playing_type":"track","item":{"id":"6rqhFgbbKwnb9MLmUQDhG6","name":"Pray For Me","duration_ms":211000,"artists":[{"name":"The Weeknd"},{"name":"Kendrick Lamar"}],"album":{"name":"Black Panther","images":[{"url":"https://example.com/a.jpg"}]}}}"#.utf8)
        let phoneTrack = SpotifyConnect.parsePlayback(playback)
        expect("телефон: разбор текущей песни аккаунта",
               phoneTrack?.title == "Pray For Me" && phoneTrack?.artist == "The Weeknd, Kendrick Lamar" && phoneTrack?.device == "iPhone Beka"
               && phoneTrack?.position == 42 && phoneTrack?.duration == 211 && phoneTrack?.isPlaying == true
               && phoneTrack?.trackID == "6rqhFgbbKwnb9MLmUQDhG6"
               && SpotifyConnect.parsePlayback(Data(#"{"currently_playing_type":"ad","item":{"name":"x"}}"#.utf8)) == nil)
        // Громкость устройства: только когда Spotify её разрешает.
        let loud = SpotifyConnect.parsePlayback(Data(#"{"device":{"name":"Колонка","supports_volume":true,"volume_percent":35},"item":{"name":"a"}}"#.utf8))
        let locked = SpotifyConnect.parsePlayback(Data(#"{"device":{"name":"iPhone","supports_volume":false,"volume_percent":100},"item":{"name":"a"}}"#.utf8))
        expect("телефон: громкость устройства", loud?.deviceVolume == 35 && locked?.deviceVolume == nil && phoneTrack?.deviceVolume == nil)
        expect("телефон: почему плеер аккаунта не виден",
               SpotifyConnect.syncStatus(code: 200, data: Data()) == nil && SpotifyConnect.syncStatus(code: 204, data: Data()) == nil
               && SpotifyConnect.syncStatus(code: 401, data: Data())?.contains("устарел") == true
               && SpotifyConnect.syncStatus(code: 403, data: Data(#"{"error":{"status":403,"message":"User not registered"}}"#.utf8))?.contains("User not registered") == true
               && SpotifyConnect.syncStatus(code: 500, data: Data())?.contains("500") == true)
        let itemsPage = Data(#"{"items":[{"item":{"id":"A1"}},{"track":{"id":"B2"}},{"item":null},{"item":{"name":"без id"}}],"next":"https://x"}"#.utf8)
        let parsedItems = TrackActions.parsePlaylistItems(itemsPage)
        expect("плейлист: песни в плейлисте из ответа Spotify",
               parsedItems?.ids == ["A1", "B2"] && parsedItems?.hasNext == true
               && TrackActions.parsePlaylistItems(Data(#"{"items":[],"next":null}"#.utf8))?.hasNext == false
               && TrackActions.parsePlaylistItems(Data("мусор".utf8)) == nil)
        expect("сообщения: удачные гаснут за секунду, ошибки позже",
               TrackActions.lifetime(of: "Добавлено в «Любимые треки».") == 1 && TrackActions.lifetime(of: "Убрано из любимых.") == 1
               && TrackActions.lifetime(of: "Spotify отказал (403)") == 6 && TrackActions.lifetime(of: nil) == 6)
        expect("лайк: адрес песни в новых запросах Spotify", SpotifyID.uri("ABC123") == "spotify%3Atrack%3AABC123")
        expect("выбор текста", LyricsStore.pick(["syncedLyrics": "[00:01.00] да", "plainLyrics": "да"])?.first?.time == 1
               && LyricsStore.pick(["plainLyrics": "да"])?.first?.time == nil && LyricsStore.pick(["instrumental": true]) == nil)

        print("lyrics: \(failures.isEmpty ? "все проверки" : "провалены:\n  " + failures.joined(separator: "\n  "))")
        return failures.isEmpty
    }

    /// Караоке: деление на слова, их время и место на экране. Текст придуман.
    private static func karaokeSelfTest(_ expect: (String, Bool) -> Void) {
        func words(_ text: String) -> [String] { Karaoke.pieces(text).map(\.text) }
        expect("караоке: слова строки",
               words("  Фонари плывут,  как рыбы ") == ["Фонари", "плывут,", "как", "рыбы"] && words("").isEmpty
               && words("夜の電車、go") == ["夜", "の", "電", "車、", "go"] && Karaoke.pieces("夜の go").map(\.glued) == [false, true, false])
        let lines = LRC.parse("[00:10.00]Фонари плывут, как рыбы\n[00:14.00]Дыши со мной\n[00:40.00]\n[00:44.00]Дыши")
        let first = Karaoke.times(lines, 0), slow = Karaoke.times(lines, 1)
        expect("караоке: время слов без разметки",
               first.count == 4 && first[0] == 10 && first == first.sorted() && first[3] < 13 && slow[2] < 16
               && Karaoke.times(lines, 2).isEmpty && Karaoke.times(lines, -1).isEmpty && Karaoke.times(lines, 3) == [44]
               && Karaoke.sung(first, at: 9.9) == 0 && Karaoke.sung(first, at: 9.96) == 1 && Karaoke.sung(first, at: 14) == 4)
        // Та же песня в каталоге: две строки слиты в одну, слово по слогам, лишнее слово и сдвиг на секунду.
        let file = """
        version: '1.0'
        metadata:
          title: Электричка
        lines:
        - text: 'Фонари плывут как рыбы, о, дыши со мной'
          start_ms: 11000
          end_ms: 16900
          words:
          - text: 'Фона'
            start_ms: 11000
          - text: 'ри '
            start_ms: 11300
          - text: 'плывут '
            start_ms: 11700
          - text: "как "
            start_ms: 12500
          - text: 'рыбы, '
            start_ms: 13000
          - text: 'о, '
            start_ms: 14000
          - text: 'дыши '
            start_ms: 15000
          - text: 'со '
            start_ms: 15800
          - text: мной
            start_ms: 16200
        - text: 'it''s'
          start_ms: 45000
          words:
          - text: 'it''s'
            start_ms: 45000
        plain: |-
          - text: 'мимо'
        """
        let parsed = Karaoke.parse(file)
        expect("караоке: слова из каталога",
               parsed.map(\.key) == ["фонари", "плывут", "как", "рыбы", "о", "дыши", "со", "мнои", "its"] && parsed[1].time == 11.7
               && Karaoke.parse(file.replacingOccurrences(of: "\n", with: "\n  ").replacingOccurrences(of: "\n  lines:", with: "\nlines:")).count == 9
               && Karaoke.parse("plain: |-\n  текст").isEmpty && Karaoke.parse("lines: []").isEmpty)
        let timed = Karaoke.attach(file, to: lines)
        func near(_ values: [Double]?, _ wanted: [Double]) -> Bool {
            values?.count == wanted.count && zip(values ?? [], wanted).allSatisfy { abs($0 - $1) < 0.001 }
        }
        expect("караоке: слова встают в свои строки без сдвига",
               near(timed?.lines[0].words, [10, 10.7, 11.5, 12]) && near(timed?.lines[1].words, [14, 14.8, 15.2])
               && timed?.lines[2].words.isEmpty == true && timed?.lines.map(\.time) == lines.map(\.time)
               && Karaoke.times(timed?.lines ?? [], 3) == [44])
        let missing = LRC.parse("[00:10.00]Фонари вдруг плывут, как рыбы\n[00:14.00]Дыши со мной")
        let filled = Karaoke.attach(file, to: missing)?.lines[0].words ?? []
        expect("караоке: ненайденное слово между соседями", filled.count == 5 && filled[1] > 10 && filled[1] < filled[2] && abs(filled[2] - 10.7) < 0.001)
        expect("караоке: чужая разметка не берётся",
               Karaoke.attach(file, to: LRC.parse("[00:10.00]Совсем другие слова\n[00:14.00]и песня другая")) == nil
               && Karaoke.attach(file, to: LRC.parse("[01:10.00]Фонари плывут, как рыбы\n[01:14.00]Дыши со мной")) == nil
               && Karaoke.attach(best: [], to: lines) == nil)
        let picked = LyricsStore.pick(["syncedLyrics": "[00:10.00]Фонари плывут, как рыбы\n[00:14.00]Дыши со мной", "hasWordSync": true, "lyricsfile": file])
        expect("караоке: время слов из своей записи", near(picked?.first?.words, [10, 10.7, 11.5, 12]))
        // Место слов: ширина буквы 10 при размере 46.
        func layout(_ text: String, _ width: CGFloat) -> Karaoke.Layout {
            Karaoke.layout(text, width: width) { CGFloat($0.count) * $1 / 4.6 }
        }
        let two = layout("один два три", 90)
        expect("караоке: раскладка слов",
               two.rows == 2 && two.size == 46 && two.places.map(\.x) == [0, 50, 0] && two.places.map(\.row) == [0, 0, 1]
               && layout("один два три четыре пять", 90).size < 46 && layout("один два три четыре пять", 90).rows <= 3
               && layout("длинноеслово", 90).size < 46 && layout("夜の電車", 25).rows == 2
               && layout("שלום לך", 200).places.map(\.x) == [30, 0])
        var clock = Karaoke.Clock()
        expect("караоке: слово не мигает, а перемотка видна сразу",
               clock.steady(10, key: "a") == 10 && clock.steady(9.9, key: "a") == 10 && clock.steady(10.1, key: "a") == 10.1
               && clock.steady(9.8, key: "a") == 9.8 && clock.steady(9.7, key: "b") == 9.7)
    }

    private static func prefsSelfTest(renderTo directory: String) -> Bool {
        var failures: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failures.append(name) } }

        // Вырез: настоящий и виртуальный для Mac без выреза.
        let real = NotchMetrics.resolve(screenWidth: 1728, left: 774.5, right: 774.5, safeTop: 32, menuBar: 32)
        expect("настоящий вырез", real == NotchMetrics.Result(width: 179, height: 32, minX: 774.5))
        let virtual = NotchMetrics.resolve(screenWidth: 1440, left: nil, right: nil, safeTop: 0, menuBar: 24)
        expect("вырез без выреза", virtual == NotchMetrics.Result(width: 180, height: 24, minX: 630))
        expect("высота строки меню", NotchMetrics.resolve(screenWidth: 1440, left: nil, right: nil, safeTop: 0, menuBar: 0).height == 22
               && NotchMetrics.resolve(screenWidth: 1440, left: nil, right: nil, safeTop: 0, menuBar: 80).height == 40)

        // Настройки: значения по умолчанию, хранение, мусор в хранилище.
        let suite = "com.beksultan.visor.snapshot.prefs"
        let defaults = UserDefaults(suiteName: suite) ?? .standard
        defaults.removePersistentDomain(forName: suite)
        let fresh = IslandPrefs(defaults: defaults)
        expect("настройки по умолчанию", fresh.autoCloseSeconds == 8 && fresh.rotationSeconds == 3 && fresh.screen == .auto && fresh.hotKey == .option)
        fresh.autoCloseSeconds = 0
        fresh.rotationSeconds = 10
        fresh.screen = .cursor
        let again = IslandPrefs(defaults: defaults)
        expect("настройки хранятся", again.autoCloseSeconds == 0 && again.rotationSeconds == 10 && again.screen == .cursor)
        defaults.set(7, forKey: "prefs.autoClose")
        defaults.set("мусор", forKey: "prefs.screen")
        let broken = IslandPrefs(defaults: defaults)
        expect("мусор в настройках", broken.autoCloseSeconds == 8 && broken.screen == .auto)
        expect("горячие клавиши", HotKeyChoice.option.carbonModifiers != HotKeyChoice.commandShift.carbonModifiers
               && Set(HotKeyChoice.allCases.map(\.title)).count == 3)
        // Правый клик по острову: спрятать глазок и таблетку, выбрать виды таблеток. По умолчанию всё показано.
        expect("видимость: по умолчанию всё показано", fresh.showEye && fresh.showCapsule && fresh.hiddenCapsules.isEmpty
               && fresh.eyeVisible && fresh.capsuleVisible && !fresh.temporarilyHidden)
        fresh.showEye = false
        fresh.hiddenCapsules = ["music", "site"]
        let wingsAgain = IslandPrefs(defaults: defaults)
        expect("видимость: хранится", !wingsAgain.showEye && wingsAgain.showCapsule && wingsAgain.hiddenCapsules == ["music", "site"])
        wingsAgain.hiddenUntil = Date().addingTimeInterval(60)
        let hiddenNow = !wingsAgain.capsuleVisible && wingsAgain.temporarilyHidden
        wingsAgain.hiddenUntil = Date().addingTimeInterval(-1)
        expect("видимость: временное скрытие прячет и само заканчивается",
               hiddenNow && wingsAgain.capsuleVisible && !wingsAgain.temporarilyHidden)
        let kinds = Set(CapsuleItem.menuKinds.map(\.kind))
        let sample: [CapsuleItem] = [.clock, .timer, .stopwatch, .meeting, .agent, .music, .site, .tasks, .battery, .limits(.claude)]
        expect("видимость: у каждого вида таблетки есть пункт меню", sample.allSatisfy { kinds.contains($0.kind) } && kinds.count == sample.count)
        // Режим «не засыпать при закрытой крышке»: разбор pmset, правило sudoers, страховка.
        expect("крышка: разбор pmset -g", LidPmset.readSleepDisabled(" SleepDisabled\t\t1\n") == true
               && LidPmset.readSleepDisabled("sleep 1\n SleepDisabled 0") == false
               && LidPmset.readSleepDisabled("sleep 1") == nil && LidPmset.readSleepDisabled("SleepDisabled x") == nil)
        expect("крышка: имя пользователя в sudoers только безопасное",
               LidPmset.isSafeUser("username") && LidPmset.isSafeUser("_svc.user-1")
               && !LidPmset.isSafeUser("bad user") && !LidPmset.isSafeUser("a;b") && !LidPmset.isSafeUser("x,y")
               && !LidPmset.isSafeUser("") && !LidPmset.isSafeUser("1abc") && !LidPmset.isSafeUser("a\"b")
               && LidPmset.sudoersLine(user: "bad user") == nil && LidPmset.installScript(user: "a;b") == nil)
        let ruleLine = LidPmset.sudoersLine(user: NSUserName()) ?? ""
        let ruleFile = URL(fileURLWithPath: directory).appendingPathComponent("lid-rule-test.txt")
        try? (ruleLine + "\n").write(to: ruleFile, atomically: true, encoding: .utf8)
        func status(_ path: String, _ arguments: [String]) -> Int32 {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: path)
            process.arguments = arguments
            process.standardOutput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            do { try process.run() } catch { return -1 }
            process.waitUntilExit()
            return process.terminationStatus
        }
        let visudoStatus = status("/usr/sbin/visudo", ["-cf", ruleFile.path])
        try? FileManager.default.removeItem(at: ruleFile)
        let script = LidPmset.installScript(user: "username") ?? ""
        expect("крышка: правило проходит настоящий visudo, а установка проверяет его перед записью",
               visudoStatus == 0 && ruleLine.contains("NOPASSWD: /usr/bin/pmset -a disablesleep 1, /usr/bin/pmset -a disablesleep 0, /usr/bin/pmset -b lowpowermode 1, /usr/bin/pmset -b lowpowermode 0")
               && script.contains("visudo -cf") && script.contains(LidPmset.rulePath) && !script.contains("\n"))
        expect("крышка: команды без пароля и проверка правила",
               LidPmset.arguments(disabled: true) == ["-n", "/usr/bin/pmset", "-a", "disablesleep", "1"]
               && LidPmset.checkArguments(disabled: false) == ["-n", "-l", "/usr/bin/pmset", "-a", "disablesleep", "0"])
        // Скрипт страховки и агент не запускаются (они меняют питание), только проверяется их синтаксис.
        let guardFile = URL(fileURLWithPath: directory).appendingPathComponent("lid-guard-test.sh")
        let plistFile = URL(fileURLWithPath: directory).appendingPathComponent("lid-agent-test.plist")
        try? LidPmset.guardScript.write(to: guardFile, atomically: true, encoding: .utf8)
        try? LidPmset.agentPlist(scriptPath: "/tmp/x.sh").write(to: plistFile, atomically: true, encoding: .utf8)
        expect("крышка: скрипт страховки и агент launchd корректны",
               status("/bin/sh", ["-n", guardFile.path]) == 0 && status("/usr/bin/plutil", ["-lint", plistFile.path]) == 0
               && LidPmset.guardScript.contains("disablesleep 0") && LidPmset.guardScript.contains("lid-session"))
        try? FileManager.default.removeItem(at: guardFile)
        try? FileManager.default.removeItem(at: plistFile)
        expect("крышка: остаток времени", LidPmset.remaining(6120) == "1:42" && LidPmset.remaining(61) == "0:01" && LidPmset.remaining(-5) == "0:00")
        let lidSuite = suite + ".lid"
        let lidDefaults = UserDefaults(suiteName: lidSuite) ?? .standard
        lidDefaults.removePersistentDomain(forName: lidSuite)
        let lidDirectory = URL(fileURLWithPath: directory)
        let lidFresh = LidAwake(defaults: lidDefaults, directory: lidDirectory)
        expect("крышка: по умолчанию 2 часа и порог 10 %", lidFresh.durationSeconds == 7200 && lidFresh.batteryFloor == 10 && !lidFresh.owned && lidFresh.endsAt == nil)
        lidFresh.durationSeconds = 0
        lidFresh.batteryFloor = 20
        lidDefaults.set(true, forKey: "visor.lid.owned")
        lidDefaults.set(Date().addingTimeInterval(600).timeIntervalSince1970, forKey: "visor.lid.endsAt")
        let lidAgain = LidAwake(defaults: lidDefaults, directory: lidDirectory)
        expect("крышка: настройки и сессия переживают перезапуск",
               lidAgain.durationSeconds == 0 && lidAgain.batteryFloor == 20 && lidAgain.owned && (lidAgain.remaining ?? 0) > 500)
        lidDefaults.set(5, forKey: "visor.lid.floor")
        lidDefaults.set(123, forKey: "visor.lid.duration")
        let lidBroken = LidAwake(defaults: lidDefaults, directory: lidDirectory)
        expect("крышка: мусор в настройках", lidBroken.batteryFloor == 10 && lidBroken.durationSeconds == 7200)
        lidDefaults.removePersistentDomain(forName: lidSuite)
        // Энергосбережение по заряду: решение, гистерезис, только своё.
        typealias Policy = PowerSaverPolicy
        expect("энергосбережение: включается на батарее ниже порога",
               Policy.decide(level: 30, percent: 28, onPower: false, lowPowerOn: false, owned: false) == .enable
               && Policy.decide(level: 30, percent: 40, onPower: false, lowPowerOn: false, owned: false) == .none
               && Policy.decide(level: 30, percent: 20, onPower: true, lowPowerOn: false, owned: false) == .none
               && Policy.decide(level: 0, percent: 5, onPower: false, lowPowerOn: false, owned: false) == .none
               && Policy.decide(level: 30, percent: 20, onPower: false, lowPowerOn: true, owned: false) == .none)
        expect("энергосбережение: выключается на зарядке или выше порога, чужое не трогает",
               Policy.decide(level: 30, percent: 20, onPower: true, lowPowerOn: true, owned: true) == .disable
               && Policy.decide(level: 30, percent: 36, onPower: false, lowPowerOn: true, owned: true) == .disable
               && Policy.decide(level: 30, percent: 33, onPower: false, lowPowerOn: true, owned: true) == .none
               && Policy.decide(level: 0, percent: 90, onPower: false, lowPowerOn: true, owned: true) == .disable
               && Policy.decide(level: 30, percent: 90, onPower: true, lowPowerOn: true, owned: false) == .none)
        expect("энергосбережение: только при закрытой крышке",
               Policy.decide(level: 30, percent: 20, onPower: false, lowPowerOn: false, owned: false, lidClosed: false) == .none
               && Policy.decide(level: 30, percent: 20, onPower: false, lowPowerOn: true, owned: true, lidClosed: false) == .disable
               && Policy.decide(level: 30, percent: 20, onPower: false, lowPowerOn: false, owned: false, lidClosed: true) == .enable)
        // Мигающие таблетки: зарядка, мало процентов, ответ агенту.
        typealias Reading = BatteryReading
        let plugged = AlertPolicy.batteryAlerts(previous: Reading(percent: 14, onPower: false), current: Reading(percent: 14, onPower: true))
        expect("таблетка: зарядку при низком заряде показывает 3 секунды",
               plugged.transient.first?.0.kind == .charging && plugged.transient.first?.1 == 3 && plugged.persistent == nil
               && plugged.transient.first?.0.text == "14% · заряжается")
        let crossing = AlertPolicy.batteryAlerts(previous: Reading(percent: 21, onPower: false), current: Reading(percent: 20, onPower: false))
        let staying = AlertPolicy.batteryAlerts(previous: Reading(percent: 20, onPower: false), current: Reading(percent: 19, onPower: false))
        let critical = AlertPolicy.batteryAlerts(previous: Reading(percent: 11, onPower: false), current: Reading(percent: 10, onPower: false))
        let fine = AlertPolicy.batteryAlerts(previous: Reading(percent: 80, onPower: false), current: Reading(percent: 79, onPower: false))
        expect("таблетка: мало процентов мигает при переходе, критический заряд пока не подключили",
               crossing.transient.first?.0.kind == .batteryLow && crossing.transient.first?.0.blink == true
               && staying.transient.isEmpty && staying.persistent == nil
               && critical.persistent?.kind == .batteryCritical && critical.transient.isEmpty
               && fine.transient.isEmpty && fine.persistent == nil)
        let blinkers = [CapsuleAlert(kind: .done, text: "", symbol: "", state: .done, blink: true), CapsuleAlert(kind: .needsAnswer, text: "", symbol: "", state: .waiting, blink: true),
                        CapsuleAlert(kind: .batteryLow, text: "", symbol: "", state: .waiting, blink: true)]
        let ended = CapsuleAlert(kind: .lidOff, text: "", symbol: "", state: .waiting, blink: true)
        expect("таблетка: конец режима «не спит» мигает, но ответ агенту важнее", ended.priority == 55 && AlertPolicy.pick([ended, blinkers[1]])?.kind == .needsAnswer
               && AlertPolicy.pick([ended, blinkers[0]])?.kind == .lidOff)
        expect("таблетка: ответ агенту важнее всего", AlertPolicy.pick(blinkers)?.kind == .needsAnswer && AlertPolicy.pick([]) == nil)
        expect("энергосбережение: команды",
               Policy.arguments(on: true) == ["-n", "/usr/bin/pmset", "-b", "lowpowermode", "1"]
               && Policy.checkArguments(on: false) == ["-n", "-l", "/usr/bin/pmset", "-b", "lowpowermode", "0"])
        expect("крышка: состояние из ioreg",
               ClosedLidActions.parseClamshell("    \"AppleClamshellState\" = Yes\n") == true
               && ClosedLidActions.parseClamshell("  \"AppleClamshellCausesSleep\" = No\n  \"AppleClamshellState\" = No") == false
               && ClosedLidActions.parseClamshell("ничего") == nil)
        let table = ClosedLidActions.parseProcessTable("  1 0\n 10 1\n 11 10\n 12 11\n 20 1\nмусор\n")
        expect("заморозка: процесс и все потомки",
               table.count == 5 && ClosedLidActions.tree(of: 10, in: table) == [10, 11, 12] && ClosedLidActions.tree(of: 20, in: table) == [20]
               && ClosedLidActions.tree(of: 99, in: table) == [99])
        let steps = HotspotPolicy.checklist(ssid: " iPhone ", hasPassword: true, locationAllowed: false)
        // Другие агенты и модели чата: общие названия событий, три пункта во вкладке, запросы в формате OpenAI.
        expect("агенты: названия событий Gemini CLI приводятся к общим",
               AgentKind.canonicalEvent("BeforeTool") == "PreToolUse" && AgentKind.canonicalEvent("AfterTool") == "PostToolUse"
               && AgentKind.canonicalEvent("BeforeAgent") == "UserPromptSubmit" && AgentKind.canonicalEvent("AfterAgent") == "Stop"
               && AgentKind.canonicalEvent("Notification") == "Notification" && AgentKind(rawValue: "custom") == .custom)
        let geminiEvents = AgentTarget.gemini.events
        expect("агенты: Gemini CLI считает тайм-аут в миллисекундах и ждёт шаблон у инструментов",
               AgentTarget.gemini.timeoutScale == 1000 && AgentTarget.claude.timeoutScale == 1
               && geminiEvents.first { $0.name == "BeforeTool" }?.matcher == "*" && geminiEvents.contains { $0.name == "AfterAgent" }
               && AgentTarget.qwen.url.path.hasSuffix("/.qwen/settings.json") && AgentTarget.gemini.displayPath == "~/.gemini/settings.json")
        typealias Pin = PinRules
        expect("три пункта во вкладке: не больше трёх, последний не убрать, мусор отбрасывается",
               Pin.toggled([ChatProvider.claude, .gemini, .openai], .qwen, on: true) == [.claude, .gemini, .openai]
               && Pin.toggled([ChatProvider.claude, .gemini], .qwen, on: true) == [.claude, .gemini, .qwen]
               && Pin.toggled([ChatProvider.claude], .claude, on: false) == [.claude]
               && Pin.toggled([ChatProvider.claude, .gemini], .claude, on: false) == [.gemini]
               && Pin.normalize(saved: ["xxx", "qwen", "qwen", "gemini", "claude", "openai"], all: ChatProvider.allCases, defaults: ChatProvider.defaultPinned) == [.qwen, .gemini, .claude]
               && Pin.normalize(saved: [], all: ChatProvider.allCases, defaults: ChatProvider.defaultPinned) == ChatProvider.defaultPinned)
        let compat = ChatAPI.request(provider: .deepseek, key: "k1", messages: [ChatMessage(role: .user, text: "привет")], model: "deepseek-reasoner")
        let compatBody = compat?.httpBody.flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] }
        expect("чат: запрос в формате OpenAI (DeepSeek)",
               compat?.url?.absoluteString == "https://api.deepseek.com/chat/completions" && compat?.value(forHTTPHeaderField: "authorization") == "Bearer k1"
               && compatBody?["model"] as? String == "deepseek-reasoner" && (compatBody?["messages"] as? [[String: String]])?.count == 2
               && ChatProvider.allCases.filter { $0.compatibleBase != nil }.count == ChatProvider.allCases.count - 2
               && ChatAPI.request(provider: .claude, key: "k", messages: [])?.url?.host == "api.anthropic.com")
        expect("чат: разбор ответа формата OpenAI",
               ChatAPI.parse(provider: .groq, data: Data(#"{"choices":[{"message":{"content":"ответ"}}]}"#.utf8)) == "ответ"
               && ChatAPI.parse(provider: .groq, data: Data(#"{"choices":[]}"#.utf8)) == nil)
        let issue = Feedback.issueURL(repository: "me/visor", kind: .bug, version: "Visor 0.1.0 (1)", macos: "macOS 15.2.0, Mac15,6")?.absoluteString ?? ""
        expect("отзыв: ссылка на форму с версией и macOS, заготовка OWNER не считается",
               issue.hasPrefix("https://github.com/me/visor/issues/new?template=bug.yml") && issue.contains("version=Visor%200.1.0%20(1)")
               && issue.contains("macos=macOS%2015.2.0,%20Mac15,6")
               && Feedback.issueURL(repository: "me/visor", kind: .feature, version: "", macos: "")?.absoluteString == "https://github.com/me/visor/issues/new?template=feature.yml"
               && Feedback.normalized("OWNER/visor") == nil && Feedback.normalized("me/visor") == "me/visor"
               && Feedback.normalized("bad repo") == nil && Feedback.normalized(nil) == nil)
        expect("самопроверка не трогает сокет запущенного Visor",
               VisorPaths.socketPath.hasPrefix("/tmp/visor-selftest-") && !VisorPaths.socketPath.contains("Application Support")
               && HookRelay.script.contains("${VISOR_SOCK:-$HOME/Library/Application Support/Visor/visor.sock}"))
        expect("автозапуск: включается один раз и только из «Программ»",
               LaunchAtLogin.shouldEnableOnFirstRun(offered: false, inApplications: true, enabled: false)
               && !LaunchAtLogin.shouldEnableOnFirstRun(offered: true, inApplications: true, enabled: false)
               && !LaunchAtLogin.shouldEnableOnFirstRun(offered: false, inApplications: false, enabled: false)
               && !LaunchAtLogin.shouldEnableOnFirstRun(offered: false, inApplications: true, enabled: true))
        expect("часы: разница с вашим временем",
               ZoneClock.offsetText(minutes: 0) == "как у вас" && ZoneClock.offsetText(minutes: 300) == "+5 ч"
               && ZoneClock.offsetText(minutes: -210) == "−3 ч 30 м" && ZoneClock.offsetText(minutes: 330) == "+5 ч 30 м")
        expect("хотспот: чек-лист и сигнал",
               steps.map(\.ok) == [true, true, false] && steps[0].title == "Название: iPhone"
               && HotspotPolicy.checklist(ssid: "", hasPassword: false, locationAllowed: true).map(\.ok) == [false, false, true]
               && HotspotPolicy.signalQuality(rssi: -50) == "сигнал хороший" && HotspotPolicy.signalQuality(rssi: -70) == "сигнал средний"
               && HotspotPolicy.signalQuality(rssi: -90) == "сигнал слабый" && HotspotPolicy.sameName("Beka\u{2019}s iPhone", "beka's iphone") && HotspotCheck.found(rssi: -50).ok && !HotspotCheck.notFound.ok)
        expect("хотспот: паузы и подсказки",
               HotspotPolicy.delay(afterAttempt: 1) == 5 && HotspotPolicy.delay(afterAttempt: 3) == 20 && HotspotPolicy.delay(afterAttempt: 9) == 30
               && HotspotPolicy.account(for: " iPhone ") == "hotspot:iPhone"
               && HotspotPolicy.suggestions(for: "beka's", among: ["Beka\u{2019}s iPhone", "Дом", "Beka\u{2019}s iPhone", " "]) == ["Beka\u{2019}s iPhone"]
               && HotspotPolicy.suggestions(for: "", among: ["A", "B"]).count == 2)
        expect("крышка: замораживать можно не всё",
               ClosedLidActions.freezable(bundle: "com.google.Chrome", policy: .regular)
               && !ClosedLidActions.freezable(bundle: "com.apple.finder", policy: .regular)
               && !ClosedLidActions.freezable(bundle: "com.apple.Terminal", policy: .regular)
               && !ClosedLidActions.freezable(bundle: "com.google.Chrome", policy: .accessory)
               && !ClosedLidActions.freezable(bundle: nil, policy: .regular))
        // Календари: предел числа и ссылка на подписку.
        expect("календарь: ссылка на подписку",
               CalendarService.subscriptionURL(from: " https://example.com/a/b.ics ")?.absoluteString == "webcal://example.com/a/b.ics"
               && CalendarService.subscriptionURL(from: "webcal://cal.example.org/x")?.scheme == "webcal"
               && CalendarService.subscriptionURL(from: "hello") == nil && CalendarService.subscriptionURL(from: "https://localhost/x") == nil)
        // Стороны глазка и таблетки.
        let sidesSuite = suite + ".sides"
        let sidesDefaults = UserDefaults(suiteName: sidesSuite) ?? .standard
        sidesDefaults.removePersistentDomain(forName: sidesSuite)
        sidesDefaults.set(true, forKey: "prefs.swapSides")
        expect("стороны: сохраняются", IslandPrefs(defaults: sidesDefaults).swapSides && !IslandPrefs(defaults: UserDefaults(suiteName: sidesSuite + "x") ?? .standard).swapSides)
        sidesDefaults.removePersistentDomain(forName: sidesSuite)
        // Порядок вкладок: перенос, хранение, мусор, скрытая вкладка.
        let orderSuite = suite + ".order"
        let orderDefaults = UserDefaults(suiteName: orderSuite) ?? .standard
        orderDefaults.removePersistentDomain(forName: orderSuite)
        let ordered = IslandModel(defaults: orderDefaults)
        expect("порядок по умолчанию", ordered.tabOrder == IslandTab.allCases)
        ordered.moveTab(.media, onto: .agents)
        expect("перенос вперёд", ordered.tabOrder.first == .media && ordered.visibleTabs.first == .media)
        ordered.moveTab(.media, by: 1)
        expect("перенос стрелкой", ordered.tabOrder.first == .agents && ordered.tabOrder[1] == .media)
        ordered.moveTab(.agents, by: -1) // дальше начала не двигается
        expect("край списка", ordered.tabOrder.first == .agents)
        expect("порядок хранится", IslandModel(defaults: orderDefaults).tabOrder == ordered.tabOrder)
        ordered.setTab(.media, enabled: false)
        expect("скрытая вкладка", !ordered.visibleTabs.contains(.media) && ordered.tabOrder.contains(.media))
        orderDefaults.set(["dev", "dev", "мусор"], forKey: "island.tabOrder")
        let broken2 = IslandModel(defaults: orderDefaults)
        expect("мусор в порядке", broken2.tabOrder.first == .dev && broken2.tabOrder.count == IslandTab.allCases.count
               && Set(broken2.tabOrder) == Set(IslandTab.allCases))
        orderDefaults.removePersistentDomain(forName: orderSuite)
        _ = LaunchAtLogin.isEnabled // чтение статуса не должно падать
        let launch = "автозапуск: \(LaunchAtLogin.isEnabled ? "включён" : "выключен"), в «Программах»: \(LaunchAtLogin.isInApplications)"

        // Вид: основные настройки и остров без выреза (высота строки меню 24).
        let model = IslandModel(defaults: defaults)
        model.page = .settings
        model.settingsTab = .general
        let general = IslandPrefs(defaults: UserDefaults(suiteName: suite + ".view") ?? .standard)
        save(GeneralSettings(prefs: general).padding(14).frame(width: 860, height: 380, alignment: .top).background(Color.black),
             to: directory + "/settings-general.png")
        let plain = IslandModel(defaults: defaults)
        let width = IslandLayout.leftWing + NotchMetrics.virtualWidth + IslandLayout.rightWing
        save(ClosedIsland(model: plain, notchWidth: NotchMetrics.virtualWidth, rowHeight: 24).frame(width: width, height: 24),
             to: directory + "/closed-no-notch.png")
        defaults.removePersistentDomain(forName: suite)
        defaults.removePersistentDomain(forName: suite + ".view")

        print("prefs: \(failures.isEmpty ? "все проверки" : "провалены:\n  " + failures.joined(separator: "\n  ")); \(launch)")
        return failures.isEmpty
    }

    private static func devSelfTest(renderTo directory: String) -> Bool {
        var failures: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failures.append(name) } }
        final class Flag { var done = false }
        func pump(_ flag: Flag, seconds: TimeInterval) {
            let end = Date().addingTimeInterval(seconds)
            while !flag.done, Date() < end { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        }

        // Разбор вывода утилит на синтетических данных.
        let bluetoothJSON = Data(#"""
        {"SPBluetoothDataType":[{"device_connected":[{"Magic Mouse":{"device_batteryLevelMain":"64%"}},
        {"AirPods Pro":{"device_batteryLevelLeft":"100%","device_batteryLevelRight":"90%","device_batteryLevelCase":"82%"}}],
        "device_not_connected":[{"Old Speaker":{"device_address":"x"}},{"AirPods Pro 2":{"device_batteryLevelCase":"40%"}}]}]}
        """#.utf8)
        let devices = SystemMonitor.parseBluetooth(bluetoothJSON)
        expect("bluetooth", devices.count == 3 && devices[0].name == "Magic Mouse" && devices[0].batteries.first?.percent == 64
               && devices[1].batteries.count == 3 && !devices[2].connected && devices[2].batteries.first?.percent == 40)

        let topText = """
        Processes: 400 total
        PID    COMMAND          %CPU
        1      launchd          9.0
        Processes: 400 total
        PID    COMMAND          %CPU
        123    Google Chrome He 45.2
        456    WindowServer     12.0
        789    top              3.1
        5      idle             0.0
        """
        let hot = SystemMonitor.parseTop(topText)
        expect("top", hot.map(\.name) == ["Google Chrome He", "WindowServer"] && hot.first?.cpu == 45.2 && hot.first?.pid == 123)

        let ports = DevAPI.parsePorts("p100\ncnode\nn*:3000\nn[::1]:3000\np200\ncControl\\x20Center\nn127.0.0.1:7000\n")
        expect("порты", ports.map(\.port) == [3000, 7000] && ports[0].exposed && !ports[1].exposed && ports[1].command == "Control Center")

        let search = Data(#"""
        {"items":[{"id":1,"number":7,"title":"Fix timer","html_url":"https://github.com/o/r/pull/7","draft":true,
        "repository_url":"https://api.github.com/repos/o/r","pull_request":{"url":"https://api.github.com/repos/o/r/pulls/7"}}]}
        """#.utf8)
        let pulls = DevAPI.parsePulls(search)
        expect("PR", pulls.count == 1 && pulls[0].repository == "o/r" && pulls[0].draft && pulls[0].apiURL != nil && pulls[0].number == 7)
        expect("sha коммита", DevAPI.parseHeadSHA(Data(#"{"head":{"sha":"abc"}}"#.utf8)) == "abc")
        func checks(_ body: String) -> CIState { DevAPI.parseChecks(Data(#"{"check_runs":\#(body)}"#.utf8)) }
        expect("проверки CI", checks(#"[{"status":"completed","conclusion":"success"}]"#) == .passing
               && checks(#"[{"status":"completed","conclusion":"failure"},{"status":"in_progress"}]"#) == .failing
               && checks(#"[{"status":"completed","conclusion":"success"},{"status":"in_progress"}]"#) == .running
               && checks("[]") == .unknown)

        let vercel = Data(#"""
        {"deployments":[{"uid":"d1","name":"site","url":"site-abc.vercel.app","state":"READY","created":1767225600000,"target":"production"},
        {"uid":"d2","name":"site","url":"x.vercel.app","readyState":"BUILDING","created":1767225600000}]}
        """#.utf8)
        let deploys = DevAPI.parseDeployments(vercel)
        expect("Vercel", deploys.count == 2 && deploys[0].state == .ready && deploys[0].production && deploys[1].state == .building
               && deploys[0].url?.absoluteString == "https://site-abc.vercel.app")

        // Связка ключей: запись, замена, удаление.
        let service = "com.beksultan.visor.selftest"
        SecretStore.delete("probe", service: service)
        let wrote = SecretStore.set("one", account: "probe", service: service)
        let replaced = SecretStore.set("two", account: "probe", service: service) && SecretStore.get("probe", service: service) == "two"
        SecretStore.delete("probe", service: service)
        expect("связка ключей", wrote && replaced && SecretStore.get("probe", service: service) == nil)

        // Настоящие счётчики этого Mac.
        let live = SystemMonitor()
        live.sample()
        RunLoop.current.run(until: Date().addingTimeInterval(0.4))
        live.sample()
        let stats = live.snapshot
        expect("счётчики", (0...1).contains(stats.cpu) && stats.memoryUsed > 0 && stats.memoryUsed < stats.memoryTotal
               && stats.batteryPercent.map { (0...100).contains($0) } ?? true)
        let flag = Flag()
        let liveServices = DevServices(hasGitHubToken: false, hasVercelToken: false)
        Task { await live.refreshBluetooth(); await live.refreshHot(); await liveServices.refreshPorts(); flag.done = true }
        pump(flag, seconds: 30)
        expect("настоящие процессы", flag.done && !live.hot.isEmpty)
        let summary = "CPU \(Int(stats.cpu * 100))%, память \(DevFormat.gigabytes(stats.memoryUsed)), батарея \(stats.batteryPercent ?? -1)%, "
            + "bluetooth \(live.bluetooth.count), процессов \(live.hot.count), портов \(liveServices.ports.count)"

        // Вид.
        let suite = "com.beksultan.visor.snapshot.dev"
        let defaults = UserDefaults(suiteName: suite) ?? .standard
        defaults.removePersistentDomain(forName: suite)
        let model = IslandModel(defaults: defaults)
        for module in IslandModule.allCases { model.setModule(module, enabled: true) }

        let preset = SystemMonitor()
        preset.snapshot = SystemSnapshot(cpu: 0.37, memoryUsed: 14_500_000_000, memoryTotal: 24 * 1_073_741_824, batteryPercent: 59,
                                         onPower: false, isCharging: false, minutesRemaining: 434, batteryTemperature: 31.4, thermal: .fair)
        preset.bluetooth = devices
        preset.hot = hot + [HotProcess(pid: 9, name: "node", cpu: 8.5)]
        func frame<V: View>(_ view: V) -> some View {
            view.padding(14).frame(width: 860, height: 380, alignment: .top).background(Color.black)
        }
        let empty = DevServices(hasGitHubToken: false, hasVercelToken: false)
        save(frame(DevPage(model: model, monitor: preset, services: empty)), to: directory + "/dev-system.png")

        let withPorts = DevServices(hasGitHubToken: true, hasVercelToken: true)
        withPorts.preset(ports: ports + [ListeningPort(pid: 301, command: "vite", port: 5173, exposed: false)],
                         pulls: .loaded([
                            PullRequest(id: 1, number: 12, title: "Таймер: звук в конце", repository: "beks/visor", url: nil, draft: false, apiURL: nil, ci: .passing),
                            PullRequest(id: 2, number: 13, title: "Dev: порты и процессы", repository: "beks/visor", url: nil, draft: true, apiURL: nil, ci: .running),
                            PullRequest(id: 3, number: 41, title: "Курсы валют", repository: "beks/site", url: nil, draft: false, apiURL: nil, ci: .failing),
                         ]),
                         deployments: .loaded(deploys))
        save(frame(DevPage(model: model, monitor: preset, services: withPorts, start: .ports)), to: directory + "/dev-ports.png")
        save(frame(DevPage(model: model, monitor: preset, services: withPorts, start: .github)), to: directory + "/dev-github.png")
        save(frame(DevPage(model: model, monitor: preset, services: withPorts, start: .vercel)), to: directory + "/dev-vercel.png")
        save(frame(DevPage(model: model, monitor: preset, services: empty, start: .github)), to: directory + "/dev-github-token.png")
        defaults.removePersistentDomain(forName: suite)

        print("dev: \(failures.isEmpty ? "все проверки" : "провалены:\n  " + failures.joined(separator: "\n  ")); \(summary)")
        return failures.isEmpty
    }

    /// Заглушка календаря: события в памяти, доступ выдаётся по запросу.
    @MainActor private final class FakeCalendar: CalendarSource {
        var access: CalendarAccess
        var events: [CalendarEvent] = []

        init(access: CalendarAccess) { self.access = access }

        func requestAccess() async -> Bool {
            access = .granted
            return true
        }

        func events(in interval: DateInterval) -> [CalendarEvent] {
            events.filter { $0.start < interval.end && $0.end > interval.start }.sorted { $0.start < $1.start }
        }

        func defaultCalendarName() -> String? { "Дом" }

        var infos: [CalendarInfo] = [
            CalendarInfo(id: "home", title: "Дом", account: "iCloud", writable: true),
            CalendarInfo(id: "school", title: "Школа", account: "Gmail", writable: true),
            CalendarInfo(id: "holidays", title: "Праздники", account: "Gmail", writable: false),
        ]
        var lastCalendarID: String?

        func calendars() -> [CalendarInfo] { infos }

        func create(title: String, start: Date, end: Date, calendarID: String?) throws -> CalendarEvent {
            lastCalendarID = calendarID
            let event = CalendarEvent(id: UUID().uuidString, title: title, start: start, end: end, isAllDay: false, calendar: "Дом",
                                      joinURL: nil, calendarID: calendarID ?? "home")
            events.append(event)
            return event
        }
    }

    /// Планы: разбор строк, дела, календарь на заглушке, ссылки на звонки. Плюс вид трёх списков.
    private static func plansSelfTest(renderTo directory: String) -> Bool {
        let cal = Calendar.current
        var failures: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failures.append(name) } }
        func at(_ day: Int, _ hour: Int = 0, _ minute: Int = 0, month: Int = 11) -> Date {
            cal.date(from: DateComponents(year: 2026, month: month, day: day, hour: hour, minute: minute)) ?? Date()
        }
        let now = at(1, 10) // воскресенье, 10:00
        func parse(_ text: String) -> ParsedEntry? { QuickParser.parse(text, now: now, calendar: cal) }

        // Разбор строк быстрого ввода.
        let a = parse("завтра 16:00 репетитор 1ч")
        expect("завтра 16:00", a?.title == "Репетитор" && a?.start == at(2, 16) && a?.durationMinutes == 60 && a?.isEvent == true)
        let b = parse("в пятницу в 15 робототехника 90 мин")
        expect("в пятницу в 15", b?.title == "Робототехника" && b?.start == at(6, 15) && b?.durationMinutes == 90)
        let c = parse("15 ноября день рождения")
        expect("15 ноября", c?.title == "День рождения" && c?.date == at(15) && c?.start == nil && c?.horizon(now: now, calendar: cal) == .month)
        let d = parse("через 3 дня 18:30 созвон по макету")
        expect("через 3 дня", d?.title == "Созвон по макету" && d?.start == at(4, 18, 30))
        let e = parse("в 16 репетитор")
        expect("в 16", e?.title == "Репетитор" && e?.start == at(1, 16))
        let f = parse("в 9 зарядка")
        expect("в 9 прошло", f?.title == "Зарядка" && f?.start == at(2, 9))
        let g = parse("сдать домашку по химии")
        expect("просто дело", g?.title == "Сдать домашку по химии" && g?.isEvent == false && g?.date == nil)
        let h = parse("завтра сдать домашку")
        expect("завтра без времени", h?.title == "Сдать домашку" && h?.date == at(2) && h?.horizon(now: now, calendar: cal) == .week)
        let i = parse("сегодня уборка")
        expect("сегодня без времени", i?.horizon(now: now, calendar: cal) == .day)
        let j = parse("послезавтра 12:30 стоматолог 1,5 часа")
        expect("полтора часа", j?.title == "Стоматолог" && j?.start == at(3, 12, 30) && j?.durationMinutes == 90)
        let k = parse("25.11 дедлайн проекта")
        expect("25.11", k?.title == "Дедлайн проекта" && k?.date == at(25))
        expect("только дата без названия", parse("завтра") == nil)
        let l = parse("в понедельник 8:00 урок")
        expect("в понедельник", l?.title == "Урок" && l?.start == at(2, 8))
        let m = parse("в воскресенье в 18 ужин")
        expect("воскресенье сегодня", m?.start == at(1, 18))
        let n = parse("в воскресенье в 9 бег")
        expect("воскресенье прошло", n?.start == at(8, 9))
        let o = parse("5 января отпуск")
        expect("январь следующего года", o?.date == cal.date(from: DateComponents(year: 2027, month: 1, day: 5)))

        // Ссылки на звонки.
        let zoom = ConferenceLink.find(in: [nil, "Звонок: https://us02web.zoom.us/j/123456?pwd=abc", "x"])
        let meet = ConferenceLink.find(in: ["https://meet.google.com/abc-defg-hij"])
        expect("ссылки", zoom?.host == "us02web.zoom.us" && meet?.host == "meet.google.com"
               && ConferenceLink.find(in: ["https://example.com/page", "просто текст"]) == nil)

        // Дела: добавление, отметка, хранение и очистка сделанного за прошлые периоды.
        final class Clock: @unchecked Sendable { var now: Date; init(_ now: Date) { self.now = now } }
        let fm = FileManager.default
        let tmp = fm.temporaryDirectory.appendingPathComponent("visor-plans-test-\(UUID().uuidString)")
        defer { try? fm.removeItem(at: tmp) }
        let clock = Clock(now)
        let store = PlansStore(directory: tmp, clock: { clock.now })
        store.add(title: "Дело дня", horizon: .day)
        store.add(title: "Дело недели", horizon: .week, due: at(5))
        store.add(title: "Дело месяца", horizon: .month)
        store.add(title: "Несделанное", horizon: .day)
        store.add(title: "   ", horizon: .day) // пустое не добавляется
        for task in store.tasks where ["Дело дня", "Дело недели", "Дело месяца"].contains(task.title) { store.toggle(task.id) }
        expect("дела", store.tasks.count == 4 && store.tasks(in: .day).first?.title == "Несделанное" && store.tasks(in: .day).last?.done == true)
        expect("хранение дел", PlansStore(directory: tmp, clock: { clock.now }).tasks.count == 4)
        clock.now = at(2, 10) // понедельник, новая неделя, тот же месяц
        let nextDay = PlansStore(directory: tmp, clock: { clock.now })
        expect("очистка недели", Set(nextDay.tasks.map(\.title)) == ["Несделанное", "Дело месяца"])
        clock.now = at(1, 10, month: 12)
        let nextMonth = PlansStore(directory: tmp, clock: { clock.now })
        expect("очистка месяца и перенос несделанного", nextMonth.tasks.map(\.title) == ["Несделанное"])

        // Календарь: доступ по запросу, ближайшие встречи, создание события.
        let fake = FakeCalendar(access: .notDetermined)
        let service = CalendarService(source: fake)
        expect("до доступа", service.access == .notDetermined && service.events(in: DateInterval(start: Date(), duration: 3600)).isEmpty)
        let real = Date()
        func event(_ title: String, from start: TimeInterval, length: TimeInterval, allDay: Bool = false, link: String? = nil) -> CalendarEvent {
            CalendarEvent(id: UUID().uuidString, title: title, start: real.addingTimeInterval(start), end: real.addingTimeInterval(start + length),
                          isAllDay: allDay, calendar: "Дом", joinURL: link.flatMap(URL.init(string:)))
        }
        fake.events = [event("Вчера", from: -86_400, length: 3600), event("Скоро", from: 1200, length: 3600),
                       event("Звонок", from: 3 * 3600, length: 3600, link: "https://meet.google.com/abc-defg-hij"),
                       event("Весь день", from: 86_400, length: 86_400, allDay: true)]
        final class Flag { var done = false }
        let flag = Flag()
        Task { await service.requestAccess(); flag.done = true }
        let wait = Date().addingTimeInterval(3)
        while !flag.done, Date() < wait { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        expect("доступ выдан", service.access == .granted)
        service.refresh()
        expect("ближайшие", service.nextEvent()?.title == "Скоро" && service.nextConference()?.title == "Звонок"
               && service.imminentEvent()?.title == "Скоро" && !service.upcoming.contains { $0.title == "Вчера" })
        let created = try? service.create(ParsedEntry(title: "Репетитор", date: nil, start: real.addingTimeInterval(5 * 3600), durationMinutes: 45))
        expect("создание", created?.title == "Репетитор" && created.map { $0.end.timeIntervalSince($0.start) } == 2700
               && fake.events.contains { $0.title == "Репетитор" })

        // Выбор календарей: скрытый не показывается, новое событие идёт в выбранный, настройки сохраняются.
        let pickSuite = "com.beksultan.visor.caltest"
        UserDefaults(suiteName: pickSuite)?.removePersistentDomain(forName: pickSuite)
        if let pickDefaults = UserDefaults(suiteName: pickSuite) {
            let pickFake = FakeCalendar(access: .granted)
            pickFake.events = [
                CalendarEvent(id: "1", title: "Дома", start: real.addingTimeInterval(600), end: real.addingTimeInterval(4200),
                              isAllDay: false, calendar: "Дом", joinURL: nil, calendarID: "home"),
                CalendarEvent(id: "2", title: "В школе", start: real.addingTimeInterval(900), end: real.addingTimeInterval(4500),
                              isAllDay: false, calendar: "Школа", joinURL: nil, calendarID: "school"),
            ]
            let pickService = CalendarService(source: pickFake, defaults: pickDefaults)
            pickService.refresh()
            expect("два календаря", pickService.upcoming.count == 2 && pickService.calendarsByAccount.map(\.account) == ["Gmail", "iCloud"] && pickService.hasGoogle)
            pickService.setVisible("school", false)
            expect("скрытый календарь", pickService.upcoming.map(\.title) == ["Дома"] && !pickService.isVisible("school"))
            pickService.setVisible("school", true)
            let order = pickService.calendars.map(\.id)
            pickService.setLimit(1)
            let firstOnly = pickService.upcoming.map(\.calendarID)
            expect("предел календарей: остаётся первый по порядку, лишний помечен",
                   order.count >= 2 && firstOnly.allSatisfy { $0 == pickService.shownIDs?.first } && !pickService.isOverLimit(order[0]) == (pickService.shownIDs?.contains(order[0]) == true)
                   && pickService.shownIDs?.count == 1 && pickService.limit == 1)
            pickService.setLimit(0)
            expect("предел календарей: «все»", pickService.shownIDs == nil && pickService.upcoming.count == 2)
            pickService.setLimit(4) // такого значения нет: остаются все
            expect("предел календарей: мусор", pickService.limit == 0)
            pickService.setVisible("school", false)
            pickService.setTarget("school")
            _ = try? pickService.create(ParsedEntry(title: "Урок", date: nil, start: real.addingTimeInterval(7200), durationMinutes: 60))
            expect("новое событие в выбранный", pickFake.lastCalendarID == "school" && pickService.destinationName == "Школа")
            pickService.setTarget("holidays") // в него нельзя писать: берётся календарь по умолчанию
            expect("только чтение", pickService.destinationName == "Дом")
            let again = CalendarService(source: pickFake, defaults: pickDefaults)
            expect("хранение выбора", !again.isVisible("school") && again.targetID == "holidays")
            UserDefaults(suiteName: pickSuite)?.removePersistentDomain(forName: pickSuite)
        }

        // Вид: сегодня, неделя, месяц.
        let showFake = FakeCalendar(access: .granted)
        let today = cal.startOfDay(for: real)
        func slot(_ title: String, day: Int, hour: Int, minutes: Int = 60, link: String? = nil) -> CalendarEvent {
            let start = (cal.date(byAdding: .day, value: day, to: today).flatMap { cal.date(bySettingHour: hour, minute: 0, second: 0, of: $0) }) ?? real
            return CalendarEvent(id: UUID().uuidString, title: title, start: start, end: start.addingTimeInterval(TimeInterval(minutes * 60)),
                                 isAllDay: false, calendar: "Дом", joinURL: link.flatMap(URL.init(string:)))
        }
        showFake.events = [slot("Репетитор, математика", day: 0, hour: 23, minutes: 30),
                           slot("Созвон по макету", day: 0, hour: 23, minutes: 30, link: "https://meet.google.com/abc-defg-hij"),
                           slot("Робототехника", day: 1, hour: 15, minutes: 90), slot("Урок химии", day: 3, hour: 9),
                           slot("ГО и зал", day: 5, hour: 16)]
        let showService = CalendarService(source: showFake)
        showService.refresh()
        let showDir = tmp.appendingPathComponent("show")
        let showPlans = PlansStore(directory: showDir)
        showPlans.add(title: "Сдать домашку по химии", horizon: .day)
        showPlans.add(title: "Сделать правки в макете Visor", horizon: .day)
        showPlans.add(title: "Подготовиться к контрольной", horizon: .week, due: cal.date(byAdding: .day, value: 4, to: today))
        showPlans.add(title: "Записаться на олимпиаду", horizon: .month)
        if let first = showPlans.tasks.first { showPlans.toggle(first.id) }
        let model = IslandModel(defaults: UserDefaults(suiteName: "com.beksultan.visor.snapshot") ?? .standard)
        for (horizon, name, height) in [(PlanHorizon.day, "day", 380.0), (.week, "week", 600.0), (.month, "month", 640.0)] {
            save(PlansPage(model: model, plans: showPlans, calendar: showService, horizon: horizon).padding(14)
                .frame(width: 860, height: height, alignment: .top).background(Color.black), to: directory + "/plans-\(name).png")
        }

        print("plans: \(failures.isEmpty ? "все проверки" : "провалены: " + failures.joined(separator: ", "))")
        return failures.isEmpty
    }

    /// Таймер, секундомер и часы на подменённых часах, плюс один настоящий таймер на секунду.
    private static func timeSelfTest(renderTo directory: String) -> Bool {
        final class Clock: @unchecked Sendable { var now = Date() }
        let suite = "com.beksultan.visor.timetest"
        UserDefaults(suiteName: suite)?.removePersistentDomain(forName: suite)
        guard let defaults = UserDefaults(suiteName: suite) else { return false }
        defer { UserDefaults(suiteName: suite)?.removePersistentDomain(forName: suite) }
        SoundEngine.shared.isMuted = true
        defer { SoundEngine.shared.isMuted = false }

        let clock = Clock()
        let store = TimeStore(defaults: defaults)
        store.clock = { clock.now }

        // Обратный отсчёт: идёт, пауза замораживает остаток, продолжение отсчитывает от остатка.
        store.start(seconds: 600, label: "Фокус")
        let running = store.isRunning && abs(store.remaining(at: clock.now.addingTimeInterval(60)) - 540) < 0.01
        clock.now = clock.now.addingTimeInterval(100)
        store.pause()
        clock.now = clock.now.addingTimeInterval(1000)
        let paused = store.isPaused && abs(store.remaining(at: clock.now) - 500) < 0.01
        store.resume()
        let resumed = store.isRunning && abs(store.remaining(at: clock.now.addingTimeInterval(100)) - 400) < 0.01

        // После перезапуска идущий таймер продолжается, а закончившийся без нас молча убирается.
        let restored = TimeStore(defaults: defaults, clock: { clock.now })
        let keeps = restored.isRunning && restored.countdown?.label == "Фокус"
        clock.now = clock.now.addingTimeInterval(10_000)
        let expired = TimeStore(defaults: defaults, clock: { clock.now }).countdown == nil

        // Настоящий таймер на секунду заканчивается сам.
        let real = TimeStore(defaults: UserDefaults(suiteName: suite + ".real") ?? defaults)
        var called = false
        real.onFinish = { called = true }
        real.start(seconds: 1, label: "Тест")
        let end = Date().addingTimeInterval(3)
        while !real.isFinished, Date() < end { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        // Сигнал звенит, пока его не выключат, и громкость растёт от 60 % до полной за 40 секунд.
        let ringing = SoundEngine.shared.isMuted || SoundEngine.shared.alarmRinging
        let finished = real.isFinished && real.remaining(at: Date()) == 0 && ringing && called
        real.reset()
        let ramp = abs(SoundEngine.alarmLevel(elapsed: 0, volume: 0.5) - 0.3) < 0.001 && abs(SoundEngine.alarmLevel(elapsed: 20, volume: 0.5) - 0.65) < 0.001
            && SoundEngine.alarmLevel(elapsed: 300, volume: 0.5) == 1
        let alarmOK = !SoundEngine.shared.alarmRinging && ramp
        UserDefaults(suiteName: suite + ".real")?.removePersistentDomain(forName: suite + ".real")

        // Своё время до секунды, шаги «−» и «+», круги таймера, «Повторить» и где таймер живёт.
        // Набор на круге: поле минут (две цифры — к секундам), время целиком справа налево, барабаны по кругу.
        var dial = DialInput()
        dial.begin(.minutes)
        var dv = dial.type("1", seconds: 25 * 60 + 30)
        dv = dial.type("2", seconds: dv)
        let toSeconds = dv == 12 * 60 + 30 && dial.mode == .seconds
        dv = dial.type("7", seconds: dv)
        dv = dial.type("5", seconds: dv)
        let capped = dv == 12 * 60 + 59
        dial.begin(.whole)
        dv = dial.type("1", seconds: 0); dv = dial.type("3", seconds: dv); dv = dial.type("0", seconds: dv)
        let whole = dv == 90
        dv = dial.back(seconds: dv)
        let backed = dv == 13
        dial.begin(.whole)
        dv = dial.type("9", seconds: 0); dv = dial.type("0", seconds: dv)
        let parsed = toSeconds && capped && whole && backed && dv == 90
        let steps = DialInput.roll(25 * 60, minutes: false, by: -1) == 25 * 60 + 59 && DialInput.roll(0, minutes: true, by: -1) == 99 * 60
            && DialInput.roll(25 * 60 + 5, minutes: true, by: 1) == 26 * 60 + 5
        let lapper = TimeStore(defaults: defaults)
        lapper.clock = { clock.now }
        lapper.start(seconds: 90, label: String(localized: "Таймер"), kind: .timer)
        clock.now = clock.now.addingTimeInterval(20)
        lapper.lap()
        clock.now = clock.now.addingTimeInterval(15)
        lapper.lap()
        lapper.lap()
        let lapsOK = lapper.countdown?.laps == [20, 15] && TimeStore.sub(for: lapper.countdown!) == .timer
        clock.now = clock.now.addingTimeInterval(10)
        lapper.again()
        let againOK = lapper.countdown?.laps == nil && lapper.countdown?.total == 90 && lapper.countdown?.kind == "timer"
            && abs(lapper.remaining(at: clock.now) - 90) < 0.01
        lapper.reset()
        let subs = TimeStore.sub(for: Countdown(total: 60, label: String(localized: "Таймер"))) == .timer
            && TimeStore.sub(for: Countdown(total: 60, label: "Фокус")) == .pomodoro
            && TimeStore.sub(for: Countdown(total: 60, label: "Свой", kind: "pomodoro")) == .pomodoro
        let countdownExtras = parsed && steps && lapsOK && againOK && subs

        // Секундомер.
        let watch = TimeStore(defaults: defaults)
        watch.clock = { clock.now }
        watch.swToggle()
        clock.now = clock.now.addingTimeInterval(12.3)
        watch.swLap()
        watch.swToggle()
        let stopped = !watch.swRunning && abs(watch.swElapsed(at: clock.now) - 12.3) < 0.01 && watch.laps.count == 1
        clock.now = clock.now.addingTimeInterval(50)
        let frozen = abs(watch.swElapsed(at: clock.now) - 12.3) < 0.01
        watch.swToggle()
        clock.now = clock.now.addingTimeInterval(5)
        let again = abs(watch.swElapsed(at: clock.now) - 17.3) < 0.01
        watch.swReset()
        let cleared = watch.swElapsed(at: clock.now) == 0 && watch.laps.isEmpty && !watch.swRunning

        // Часы: города сохраняются, неизвестный пояс отбрасывается.
        let zones = TimeStore(defaults: defaults)
        zones.addZone("Europe/Paris")
        zones.addZone("Nowhere/Land")
        zones.removeZone("Asia/Tokyo")
        let zonesSaved = TimeStore(defaults: defaults).zones == ["Asia/Almaty", "Europe/London", "America/New_York", "Europe/Paris"]
        let names = TimeStore.name(of: "Asia/Almaty") == "Алматы" && TimeStore.name(of: "Africa/Cairo") == "Cairo"

        let formats = TimeFormat.clock(1122) == "18:42" && TimeFormat.clock(3900) == "1:05:00"
            && TimeFormat.stopwatch(83.4) == "01:23.4"

        // Вид: Pomodoro на ходу, часы, секундомер и капсула в острове.
        let showSuite = suite + ".show"
        UserDefaults(suiteName: showSuite)?.removePersistentDomain(forName: showSuite)
        let show = TimeStore(defaults: UserDefaults(suiteName: showSuite) ?? defaults)
        show.start(seconds: 1122, label: String(localized: "Фокус"))
        let model = IslandModel(defaults: UserDefaults(suiteName: "com.beksultan.visor.snapshot") ?? .standard)
        show.sub = .pomodoro
        save(TimePage(model: model, store: show).padding(14).frame(width: 860, height: 300, alignment: .top).background(Color.black),
             to: directory + "/time-pomodoro.png")
        show.sub = .timer
        save(TimePage(model: model, store: show).padding(14).frame(width: 860, height: 300, alignment: .top).background(Color.black),
             to: directory + "/time-timer.png")
        show.sub = .stopwatch
        save(TimePage(model: model, store: show).padding(14).frame(width: 860, height: 300, alignment: .top).background(Color.black),
             to: directory + "/time-stopwatch.png")
        show.sub = .clocks
        save(TimePage(model: model, store: show).padding(14).frame(width: 860, height: 300, alignment: .top).background(Color.black),
             to: directory + "/time-clocks.png")
        save(TimerCapsule(store: show).padding(14).background(Color.black), to: directory + "/time-capsule.png")
        // Запущенный таймер: круг в центре; с кругом, на паузе и когда время вышло.
        let states = TimeStore(defaults: UserDefaults(suiteName: showSuite + ".states") ?? defaults)
        states.clock = { clock.now }
        states.sub = .timer
        states.start(seconds: 300, label: String(localized: "Таймер"), kind: .timer)
        clock.now = clock.now.addingTimeInterval(42)
        states.lap()
        clock.now = clock.now.addingTimeInterval(30)
        save(TimePage(model: model, store: states).padding(14).frame(width: 860, height: 300, alignment: .top).background(Color.black),
             to: directory + "/time-timer-lap.png")
        states.pause()
        save(TimePage(model: model, store: states).padding(14).frame(width: 860, height: 300, alignment: .top).background(Color.black),
             to: directory + "/time-timer-paused.png")
        save(TimePage(model: model, store: TimeStore(defaults: UserDefaults(suiteName: showSuite + ".idle") ?? defaults)).padding(14)
                .frame(width: 860, height: 300, alignment: .top).background(Color.black), to: directory + "/time-pomodoro-setup.png")
        states.reset()
        // Время вышло: настоящий таймер на долю секунды (звук в самопроверке выключен).
        states.clock = { Date() }
        states.start(seconds: 0.2, label: String(localized: "Таймер"), kind: .timer)
        let ends = Date().addingTimeInterval(2)
        while !states.isFinished, Date() < ends { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        save(TimePage(model: model, store: states).padding(14).frame(width: 860, height: 300, alignment: .top).background(Color.black),
             to: directory + "/time-timer-finished.png")
        save(HStack(spacing: 12) {
            TimerPill(left: 0, total: 300, finished: true)
            TimerPill(left: 0, total: 300, finished: true, dimmed: true)
        }.padding(14).background(Color.black), to: directory + "/time-capsule-finished.png")
        states.reset()
        UserDefaults(suiteName: showSuite + ".states")?.removePersistentDomain(forName: showSuite + ".states")
        UserDefaults(suiteName: showSuite + ".idle")?.removePersistentDomain(forName: showSuite + ".idle")
        // Таблетка таймера во всех состояниях: идёт, янтарный хвост, пауза, готово; лежачая и стоячая.
        // Таблетка таймера: время без ведущего нуля, шкала и янтарный хвост: последние 5% времени, от часа — 1,5%.
        let pill = TimeFormat.short(190) == "3:10" && TimeFormat.short(1122) == "18:42" && TimeFormat.short(4210) == "1:10:10" && TimeFormat.short(0) == "0:00"
               && TimerPill.fraction(left: 375, total: 1500) == 0.25 && TimerPill.fraction(left: 10, total: 0) == 0
               && TimerPill.warns(left: 74, total: 1500, finished: false) && !TimerPill.warns(left: 76, total: 1500, finished: false)
               && !TimerPill.warns(left: 60, total: 1500, finished: true) && !TimerPill.warns(left: 1122, total: 1500, finished: false)
               && TimerPill.warns(left: 170, total: 3540, finished: false) && !TimerPill.warns(left: 60, total: 3600, finished: false)
               && TimerPill.warns(left: 53, total: 3600, finished: false) && TimerPill.warns(left: 80, total: 5400, finished: false)
               && !TimerPill.warns(left: 82, total: 5400, finished: false) && !TimerPill.warns(left: 0, total: 0, finished: false)
        save(HStack(alignment: .top, spacing: 16) {
            VStack(alignment: .leading, spacing: 10) {
                TimerPill(left: 1122, total: 1500)
                TimerPill(left: 60, total: 1500)
                TimerPill(left: 700, total: 1500, paused: true)
                TimerPill(left: 0, total: 1500, finished: true)
                TimerPill(left: 4210, total: 5400)
            }
            ForEach([(1122.0, false), (60.0, false), (700.0, true)], id: \.0) { left, paused in
                StandingChip(text: TimeFormat.short(left), tint: TimerPill.warns(left: left, total: 1500, finished: false) ? AgentState.waiting.color : nil,
                             progress: TimerPill.fraction(left: left, total: 1500), muted: paused) {
                    Image(systemName: paused ? "pause.fill" : "timer").font(.system(size: paused ? 9.5 : 11, weight: .semibold))
                }
            }
        }
        .padding(14).background(Color.black), to: directory + "/time-capsule-states.png")
        show.reset()
        UserDefaults(suiteName: showSuite)?.removePersistentDomain(forName: showSuite)

        print("time: run=\(running) pause=\(paused) resume=\(resumed) restore=\(keeps) expired=\(expired) finish=\(finished) alarm=\(alarmOK) watch=\(stopped && frozen && again && cleared) zones=\(zonesSaved && names) formats=\(formats) pill=\(pill) seconds=\(parsed) steps=\(steps) laps=\(lapsOK) again=\(againOK) subs=\(subs)")
        return running && paused && resumed && keeps && expired && finished && alarmOK && stopped && frozen && again && cleared && zonesSaved && names && formats && pill
            && countdownExtras
    }

    /// Разбор лимитов Claude и Codex на образцах.
    private static func limitsSelfTest() -> Bool {
        // Настоящий JSON, как его читает приложение: числа приходят как NSNumber, а не как литералы Swift.
        func json(_ text: String) -> [String: Any] {
            ((try? JSONSerialization.jsonObject(with: Data(text.utf8))) as? [String: Any]) ?? [:]
        }
        let future = Int(Date().timeIntervalSince1970) + 7200
        let claude = PlanParser.claude(payload: json(#"{"rate_limits":{"five_hour":{"used_percentage":42.5,"resets_at":\#(future)},"seven_day":{"used_percentage":18,"resets_at":\#(future + 259200)}}}"#))
        let claudeOK = claude?.fiveHour?.usedPct == 42.5 && claude?.sevenDay?.usedPct == 18
        // Миллисекунды вместо секунд отбрасываются.
        let milliseconds = PlanParser.claude(payload: json(#"{"rate_limits":{"five_hour":{"used_percentage":42,"resets_at":99999999999999}}}"#)) == nil
        let codex = PlanParser.codex(result: json(#"{"rateLimits":{"primary":{"usedPercent":30,"resetsAt":\#(future),"windowDurationMins":300},"secondary":{"usedPercent":70.5,"resetsAt":\#(future),"windowDurationMins":10080}}}"#))
        let codexOK = codex?.fiveHour?.usedPct == 30 && codex?.sevenDay?.usedPct == 70.5
        let expired = PlanWindow(usedPct: 80, resetsAt: Date().addingTimeInterval(-5)).effectivePct() == 0
        // Ответ /api/oauth/usage: проценты, ISO-время с микросекундами, пустое окно без сброса.
        let oauth = ClaudeUsage.parse(Data(#"{"five_hour":{"utilization":37.0,"resets_at":"2099-01-01T10:00:00.123456+00:00"},"seven_day":{"utilization":5,"resets_at":null},"seven_day_opus":null}"#.utf8))
        let oauthOK = oauth?.fiveHour?.usedPct == 37 && oauth?.fiveHour.map { $0.resetsAt > Date() } == true && oauth?.sevenDay?.usedPct == 5
        // Лимиты моделей: Fable из `limits`, ChatGPT-модель из `rateLimitsByLimitId` Codex (общий «codex» не в счёт).
        let scoped = ClaudeUsage.parse(Data(#"{"five_hour":{"utilization":7,"resets_at":"2099-01-01T10:00:00+00:00"},"limits":[{"kind":"weekly_all","percent":19},{"kind":"weekly_scoped","percent":30,"percent_precise":29.8,"resets_at":"2099-01-01T10:00:00.216930+00:00","scope":{"model":{"id":null,"display_name":"Fable"}}}],"seven_day_opus":{"utilization":12,"resets_at":null}}"#.utf8))
        let codexModels = PlanParser.codex(result: json(#"{"rateLimits":{"primary":{"usedPercent":5,"resetsAt":\#(future),"windowDurationMins":300}},"rateLimitsByLimitId":{"codex":{"limitId":"codex","primary":{"usedPercent":5,"resetsAt":\#(future)}},"astra":{"limitId":"astra","limitName":"Astra","primary":{"usedPercent":10,"resetsAt":\#(future)},"secondary":{"usedPercent":44,"resetsAt":\#(future)}}}}"#))
        let modelsOK = scoped?.models?.map(\.name) == ["Fable", "Opus"] && scoped?.models?.first?.window.usedPct == 29.8
            && codexModels?.models?.count == 1 && codexModels?.models?.first?.name == "Astra" && codexModels?.models?.first?.window.usedPct == 44
        let creds = ClaudeUsage.parseCredentials(Data(#"{"claudeAiOauth":{"accessToken":"t","expiresAt":4102444800000}}"#.utf8))
        let credsOK = creds?.token == "t" && ClaudeUsage.parseCredentials(Data(#"{"mcpOAuth":{}}"#.utf8)) == nil
        // Севшие наушники: сообщение на 20 % и ещё раз на 10 %, кейс не в счёт, отключённые забываются.
        func pods(_ right: Int, case box: Int = 5, connected: Bool = true) -> [BluetoothDevice] {
            [BluetoothDevice(name: "AirPods", connected: connected, batteries: [
                BluetoothBattery(label: "Левый", percent: 80), BluetoothBattery(label: "Правый", percent: right),
                BluetoothBattery(label: "Кейс", percent: box)])]
        }
        let full = AlertPolicy.deviceAlerts(previous: [:], devices: pods(60))
        let low = AlertPolicy.deviceAlerts(previous: full.state, devices: pods(22 - 3))
        let again = AlertPolicy.deviceAlerts(previous: low.state, devices: pods(18))
        let critical = AlertPolicy.deviceAlerts(previous: again.state, devices: pods(9))
        let gone = AlertPolicy.deviceAlerts(previous: critical.state, devices: pods(9, connected: false))
        let devicesOK = full.alerts.isEmpty && low.alerts.first?.text == "AirPods · 19%" && again.alerts.isEmpty
            && critical.alerts.first?.state == .error && gone.state.isEmpty
        // Плейлисты для экрана выбора: новое поле items.total и старое tracks.total, склонение «песня».
        let lists = PlaylistLibrary.parseSpotify(Data(#"{"items":[{"id":"a","name":"Дорога","items":{"total":21},"owner":{"display_name":"Я"}},{"id":"b","name":"Старый","tracks":{"total":3}},{"name":"без id"}]}"#.utf8))
        let listsOK = lists.count == 2 && PlaylistsScreen.detail(lists[0]) == "21 песня · Я" && PlaylistsScreen.detail(lists[1]) == "3 песни"
            && PlaylistsScreen.songs(11) == "песен" && PlaylistLibrary.parseAppleNames("Рок\n\n Джаз \n").map(\.name) == ["Рок", "Джаз"]
        let now = Date()
        let ageOK = LimitsCard.ageText(updated: now.addingTimeInterval(-5 * 60), now: now) == nil
            && LimitsCard.ageText(updated: now.addingTimeInterval(-25 * 60), now: now) == "25 мин назад"
            && LimitsCard.ageText(updated: now.addingTimeInterval(-3 * 3600), now: now) == "3 ч назад"
            && LimitsCard.ageText(updated: now.addingTimeInterval(-50 * 3600), now: now) == "2 д назад"
        // Ползунки Awake: срок с шагом 5 минут и «пока не выключу» в конце, пороги с шагом 2 %.
        let sliderOK = LidPmset.title(seconds: LidPmset.seconds(step: 17)) == "1 ч 25 мин"
            && LidPmset.seconds(step: LidPmset.lastStep) == 0 && LidPmset.step(seconds: 0) == LidPmset.lastStep
            && LidPmset.normalized(seconds: 7200) == 7200 && LidPmset.normalized(seconds: 100_000) == 12 * 3600
            && LidPmset.title(seconds: 300) == "5 мин" && LidAwake.normalizedFloor(11) == 10
            && PowerSaverPolicy.normalizedLevel(33) == 32 && PowerSaverPolicy.normalizedLevel(500) == 80
        // Вход в сервисы: страницы входа уходят в большое окно, вход виден по cookie сессии.
        func page(_ text: String) -> Bool { WebService2.isLoginPage(URL(string: text)!) }
        let loginOK = page("https://accounts.google.com/ServiceLogin?service=youtube") && page("https://accounts.spotify.com/ru/login")
            && page("https://passport.yandex.ru/auth") && page("https://soundcloud.com/signin") && !page("https://music.youtube.com/")
            && !page("https://open.spotify.com/") && !page("https://soundcloud.com/discover")
            && WebService2.signedIn(cookies: [("open.spotify.com", "sp_dc")], service: .spotify)
            && WebService2.signedIn(cookies: [("youtube.com", "__Secure-3PAPISID")], service: .ytmusic)
            && !WebService2.signedIn(cookies: [("youtube.com", "VISITOR_INFO1_LIVE")], service: .ytmusic)
            && !WebService2.signedIn(cookies: [("notyandex.ru", "Session_id")], service: .yandex)
        // Нет доступа к Музыке: osascript пишет -1743 в поток ошибок.
        let deniedOK = Shell.isAutomationDenied("execution error: Not authorized to send Apple events to Music. (-1743)")
            && !Shell.isAutomationDenied("execution error: Music got an error: Can’t get name of current track. (-1728)")
        return claudeOK && milliseconds && codexOK && expired && oauthOK && modelsOK && credsOK && devicesOK && listsOK && ageOK && sliderOK && loginOK && deniedOK
    }

    /// Настоящий скрипт-ретранслятор против настоящего сервера на сокете, без агентов.
    private static func socketSelfTest() -> Bool {
        SoundEngine.shared.isMuted = true
        defer { SoundEngine.shared.isMuted = false }
        HookRelay.install()
        let server = HookServer()
        do {
            try server.start { request in
                Task { @MainActor in AgentCenter.shared.handle(request) }
            }
        } catch {
            print("socket: сервер не запустился \(error)")
            return false
        }

        func spawn(_ agent: String, wait: Int, desktop: Int? = nil, entrypoint: String? = nil, payload: String) -> (process: Process, out: Pipe) {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/bin/sh")
            process.arguments = [VisorPaths.relayURL.path, agent, String(wait)] + (desktop.map { [String($0)] } ?? [])
            // Откуда запущен Claude, решает тест, а не окружение, в котором идёт самопроверка.
            var environment = ProcessInfo.processInfo.environment.merging(["VISOR_SOCK": VisorPaths.socketPath]) { $1 }
            environment["CLAUDE_CODE_ENTRYPOINT"] = entrypoint
            process.environment = environment
            let input = Pipe(), output = Pipe()
            process.standardInput = input
            process.standardOutput = output
            process.standardError = FileHandle.nullDevice
            try? process.run()
            input.fileHandleForWriting.write(Data((payload + "\n").utf8))
            try? input.fileHandleForWriting.close()
            return (process, output)
        }
        func pump(until limit: TimeInterval, _ done: () -> Bool) {
            let end = Date().addingTimeInterval(limit)
            while !done(), Date() < end { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        }

        // 1. Обычное событие: ответа нет, ретранслятор выходит быстро, сессия появилась.
        let started = Date()
        let stop = spawn("claude", wait: 3, payload: #"{"hook_event_name":"Stop","session_id":"sock1","cwd":"/tmp/sock"}"#)
        pump(until: 5) { !stop.process.isRunning }
        let stopOut = (try? stop.out.fileHandleForReading.readToEnd()) ?? Data()
        let quick = Date().timeIntervalSince(started) < 2
        let stopOK = !stop.process.isRunning && stop.process.terminationStatus == 0 && stopOut.isEmpty
            && AgentCenter.shared.sessions["claude:sock1"] != nil && quick

        // 2. Запрос прав: ретранслятор ждёт, пока не нажмут «Разрешить».
        let ask = spawn("claude", wait: 20, payload: #"{"hook_event_name":"PermissionRequest","session_id":"sock1","cwd":"/tmp/sock","tool_name":"Bash","tool_input":{"command":"ls"}}"#)
        pump(until: 5) { !AgentCenter.shared.permissions.isEmpty }
        let held = AgentCenter.shared.permissions.count == 1 && ask.process.isRunning
        if let id = AgentCenter.shared.permissions.first?.id { AgentCenter.shared.decide(id, .allow) }
        pump(until: 5) { !ask.process.isRunning }
        let askOut = String(data: (try? ask.out.fileHandleForReading.readToEnd()) ?? Data(), encoding: .utf8) ?? ""
        let askOK = held && !ask.process.isRunning && askOut.contains("\"behavior\":\"allow\"") && askOut.contains("PermissionRequest")

        // 2б. Вопрос из приложения Claude: карточка ждёт почти час (ретранслятор 3590 с), ответ уходит с `answers`.
        // Тот же хук в терминале ждёт, как раньше, 110 секунд. Прежде и в приложении было 110 секунд, и карточка
        // пропадала на середине ответа на два вопроса: ответ из острова не доходил.
        let question = #"{"hook_event_name":"PermissionRequest","session_id":"sock3","cwd":"/tmp/sock","tool_name":"AskUserQuestion","tool_input":{"questions":[{"question":"Что менять?","header":"Что","multiSelect":true,"options":[{"label":"Постройки","description":""},{"label":"Природа","description":""}]}]}}"#
        let desktopAsk = spawn("claude", wait: 118, desktop: 3590, entrypoint: "claude-desktop", payload: question)
        pump(until: 5) { !AgentCenter.shared.permissions.isEmpty }
        let desktopLimit = AgentCenter.shared.permissions.first?.waitLimit
        if let id = AgentCenter.shared.permissions.first?.id { AgentCenter.shared.answer(id, answers: ["Что менять?": "Постройки"]) }
        pump(until: 5) { !desktopAsk.process.isRunning }
        let desktopOut = String(data: (try? desktopAsk.out.fileHandleForReading.readToEnd()) ?? Data(), encoding: .utf8) ?? ""
        let terminalAsk = spawn("claude", wait: 118, desktop: 3590, entrypoint: "cli", payload: question)
        pump(until: 5) { !AgentCenter.shared.permissions.isEmpty }
        let terminalLimit = AgentCenter.shared.permissions.first?.waitLimit
        if let id = AgentCenter.shared.permissions.first?.id { AgentCenter.shared.answerInTerminal(id) }
        pump(until: 5) { !terminalAsk.process.isRunning }
        let longOK = desktopLimit == 3582 && terminalLimit == 110 && !desktopAsk.process.isRunning && !terminalAsk.process.isRunning
            && desktopOut.contains("\"answers\":{\"Что менять?\":\"Постройки\"}") && desktopOut.contains("\"behavior\":\"allow\"")
        if !longOK { print("socket long: desktop=\(desktopLimit.map { "\($0)" } ?? "нет") terminal=\(terminalLimit.map { "\($0)" } ?? "нет") out=\(desktopOut.prefix(160))") }

        // 4. Строка состояния Claude Code: лимиты доходят до приложения, прежняя строка продолжает печатать.
        let usageKey = "plan.usage.claude"
        let savedUsage = UserDefaults.standard.data(forKey: usageKey) // тест не должен портить сохранённые лимиты
        defer {
            if let savedUsage { UserDefaults.standard.set(savedUsage, forKey: usageKey) } else { UserDefaults.standard.removeObject(forKey: usageKey) }
        }
        func runStatus(_ payload: String) -> (ok: Bool, out: String) {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/bin/sh")
            process.arguments = [VisorPaths.statusRelayURL.path]
            process.environment = ProcessInfo.processInfo.environment.merging(["VISOR_SOCK": VisorPaths.socketPath]) { $1 }
            let input = Pipe(), output = Pipe()
            process.standardInput = input
            process.standardOutput = output
            process.standardError = FileHandle.nullDevice
            try? process.run()
            input.fileHandleForWriting.write(Data((payload + "\n").utf8))
            try? input.fileHandleForWriting.close()
            pump(until: 5) { !process.isRunning }
            let text = String(data: (try? output.fileHandleForReading.readToEnd()) ?? Data(), encoding: .utf8) ?? ""
            return (!process.isRunning && process.terminationStatus == 0, text)
        }
        let reset = Int(Date().timeIntervalSince1970) + 3600
        let statusPayload = #"{"session_id":"s","rate_limits":{"five_hour":{"used_percentage":55,"resets_at":\#(reset)},"seven_day":{"used_percentage":9,"resets_at":\#(reset + 86400)}}}"#
        let plain = runStatus(statusPayload)
        pump(until: 2) { AgentCenter.shared.usage[.claude]?.fiveHour?.usedPct == 55 }
        var statusOK = plain.ok && plain.out.isEmpty && AgentCenter.shared.usage[.claude]?.fiveHour?.usedPct == 55
            && AgentCenter.shared.usage[.claude]?.sevenDay?.usedPct == 9
        if !FileManager.default.fileExists(atPath: VisorPaths.previousStatusLineURL.path) {
            try? "echo PREV-OK".write(to: VisorPaths.previousStatusLineURL, atomically: true, encoding: .utf8)
            let chained = runStatus(statusPayload)
            try? FileManager.default.removeItem(at: VisorPaths.previousStatusLineURL)
            statusOK = statusOK && chained.ok && chained.out.contains("PREV-OK")
        }

        // 3. Приложение не запущено: ретранслятор тихо выходит с кодом 0.
        server.stop()
        let gone = Date()
        let none = spawn("claude", wait: 3, payload: #"{"hook_event_name":"Stop","session_id":"sock2"}"#)
        pump(until: 5) { !none.process.isRunning }
        let noneOK = !none.process.isRunning && none.process.terminationStatus == 0 && Date().timeIntervalSince(gone) < 2

        print("socket: stop=\(stopOK) ask=\(askOK) long=\(longOK) status=\(statusOK) noServer=\(noneOK)")
        return stopOK && askOK && longOK && statusOK && noneOK
    }

    /// Прогоняет события агента через AgentCenter без сокета.
    private static func agentFlowSelfTest() -> Bool {
        let center = AgentCenter.shared
        func send(_ agent: String, _ json: [String: Any]) -> String? {
            let body = (try? JSONSerialization.data(withJSONObject: json)) ?? Data()
            let reply = HookReply(fd: -1)
            center.handle(HookRequest(agent: agent, body: body, reply: reply))
            return nil
        }
        _ = send("claude", ["hook_event_name": "SessionStart", "session_id": "t1", "cwd": "/tmp/proj"])
        let idleAfterStart = center.sessions["claude:t1"]?.state == .done
        _ = send("claude", ["hook_event_name": "UserPromptSubmit", "session_id": "t1"])
        let working = center.summary.state == .working
        _ = send("claude", ["hook_event_name": "PermissionRequest", "session_id": "t1", "tool_name": "Bash",
                            "tool_input": ["command": "npm run build"]])
        let waiting = center.summary.state == .waiting && center.permissions.count == 1
        let id = center.permissions.first?.id
        if let id { center.decide(id, .allow) }
        let resumed = center.permissions.isEmpty && center.sessions["claude:t1"]?.state == .working
        // Карточка приложения Claude «Начать в отдельной сессии?»: прав не просит, но ждёт клика.
        _ = send("claude", ["hook_event_name": "PreToolUse", "session_id": "t1", "tool_name": "mcp__ccd_session__start_session",
                            "tool_input": ["initiation": "offer", "title": "5 скинов"]])
        let offered = center.summary.state == .waiting && center.offerSession?.offer == "5 скинов" && center.permissions.isEmpty
        _ = send("claude", ["hook_event_name": "PostToolUse", "session_id": "t1", "tool_name": "mcp__ccd_session__start_session"])
        let picked = center.offerSession == nil && center.sessions["claude:t1"]?.state == .working
        // Запуск уже выбранной сессии карточки не показывает.
        _ = send("claude", ["hook_event_name": "PreToolUse", "session_id": "t1", "tool_name": "mcp__ccd_session__start_session",
                            "tool_input": ["proposal_id": "task_1", "prompt": "x"]])
        let launched = center.offerSession == nil && center.sessions["claude:t1"]?.state == .working
        // Карточку бросили (новый запрос пользователя): она гаснет.
        _ = send("claude", ["hook_event_name": "PreToolUse", "session_id": "t1", "tool_name": "mcp__ccd_session__start_session",
                            "tool_input": ["initiation": "offer", "title": "ещё"]])
        _ = send("claude", ["hook_event_name": "UserPromptSubmit", "session_id": "t1"])
        let dropped = center.offerSession == nil && center.sessions["claude:t1"]?.state == .working
        // Доступ к компьютеру: хук не может его разрешить, поэтому кнопки «Разрешить» нет, хук отпущен сразу,
        // а остров ждёт ответа в приложении Claude. Разрешили там — карточка гаснет.
        _ = send("claude", ["hook_event_name": "PreToolUse", "session_id": "t1", "tool_name": "mcp__computer-use__request_access",
                            "tool_input": ["apps": ["RobloxStudio"], "reason": "Открыть место"]])
        _ = send("claude", ["hook_event_name": "PermissionRequest", "session_id": "t1", "tool_name": "mcp__computer-use__request_access",
                            "tool_input": ["apps": ["RobloxStudio"], "reason": "Открыть место"]])
        let accessAsked = center.permissions.isEmpty && center.summary.state == .waiting
            && center.offerSession?.offerKind == .access && center.offerSession?.offer == "RobloxStudio: Открыть место"
        _ = send("claude", ["hook_event_name": "PostToolUse", "session_id": "t1", "tool_name": "mcp__computer-use__request_access"])
        let accessGranted = center.offerSession == nil && center.sessions["claude:t1"]?.state == .working
        let offerOK = offered && picked && launched && dropped && accessAsked && accessGranted
        _ = send("claude", ["hook_event_name": "Stop", "session_id": "t1"])
        let done = center.summary.state == .done && center.focusSession != nil
        // «Готово» гаснет через 2 минуты, а сессия остаётся в списке.
        center.backdateForSnapshot("claude:t1", by: 130)
        let faded = center.summary.state == .idle && center.focusSession == nil && center.sessions["claude:t1"] != nil
        // «Ждёт вас» не гаснет, сколько бы ни прошло времени.
        _ = send("claude", ["hook_event_name": "Notification", "session_id": "t1", "message": "Claude needs your permission"])
        center.backdateForSnapshot("claude:t1", by: 3600)
        let waitStays = center.summary.state == .waiting && center.focusSession != nil
        _ = send("claude", ["hook_event_name": "Stop", "session_id": "t1"])
        _ = send("claude", ["hook_event_name": "SessionEnd", "session_id": "t1"])
        let gone = center.sessions.isEmpty && center.summary.state == .idle

        // Формат ответа на запрос прав.
        let probe = AgentPermission(sessionKey: "k", agent: .claude, tool: "Bash", summary: "", suggestions: nil, reply: HookReply(fd: -1))
        let allow = AgentCenter.hookOutput(for: probe, decision: .allow) ?? ""
        let deny = AgentCenter.hookOutput(for: probe, decision: .deny) ?? ""
        let format = allow.contains("\"behavior\":\"allow\"") && allow.contains("PermissionRequest")
            && deny.contains("\"behavior\":\"deny\"")
        if !offerOK { print("agent flow: offer=\(offered) picked=\(picked) launched=\(launched) dropped=\(dropped) access=\(accessAsked) granted=\(accessGranted)") }
        return idleAfterStart && working && waiting && resumed && offerOK && done && faded && waitStays && gone && format
    }

    /// Меняем настройки в одной модели и читаем их из новой на том же хранилище.
    private static func persistenceSelfTest() -> Bool {
        let name = "com.beksultan.visor.selftest"
        guard let suite = UserDefaults(suiteName: name) else { return false }
        suite.removePersistentDomain(forName: name)
        defer { suite.removePersistentDomain(forName: name) }

        let first = IslandModel(defaults: suite)
        let startsClean = first.tab == .agents
            && first.visibleTabs.count == IslandTab.allCases.count
            && first.enabledModules.isEmpty
            && !first.isMuted
        first.setTab(.chat, enabled: false)
        first.setTab(.agents, enabled: false) // должна остаться включённой
        first.select(.time)
        first.toggleMute()
        first.setModule(.github, enabled: true)

        let second = IslandModel(defaults: suite)
        let restored = second.tab == .time
            && !second.enabledTabs.contains(.chat)
            && second.enabledTabs.contains(.agents)
            && second.isMuted
            && second.enabledModules == [.github]

        // Если выбранную вкладку выключить, остров возвращается на «Агенты».
        second.setTab(.time, enabled: false)
        let fallsBack = second.tab == .agents
        SoundEngine.shared.isMuted = false
        return startsClean && restored && fallsBack
    }

    /// Модуль «Трекпад»: правила жеста на поддельных касаниях. Громкость, яркость и курсор здесь не трогаются.
    private static func edgeSelfTest(_ expect: (String, Bool) -> Void) {
        func finger(_ x: Float, _ y: Float, id: Int32 = 1) -> EdgeTouch { EdgeTouch(id: id, x: x, y: y) }
        let palm = EdgeTouch(id: 9, x: 0.6, y: 0.1, size: 2.6, aspect: 1.5)
        /// Кадры подряд при зажатой клавише. Возвращает шаги без пустых.
        func run(_ tracker: inout EdgeTracker, _ frames: [[EdgeTouch]], held: Bool = true) -> [EdgeTracker.Step] {
            frames.map { tracker.step($0, held: held) }.filter { $0 != .none }
        }
        func distance(_ steps: [EdgeTracker.Step]) -> Float { steps.reduce(0) { if case .moved(_, let by) = $1 { $0 + by } else { $0 } } }

        var tracker = EdgeTracker()
        let up = run(&tracker, [[finger(0.95, 0.30)], [finger(0.95, 0.305)], [finger(0.95, 0.32)], [finger(0.95, 0.42)], [finger(0.94, 0.52)], []])
        expect("край: жест справа вверх, без прыжка", up.first == .began(.right) && up.dropFirst().first == .moved(.right, 0)
               && abs(distance(up) - 0.20) < 0.0001 && up.last == .ended(.right) && tracker.side == nil)
        let down = run(&tracker, [[finger(0.03, 0.80, id: 2)], [finger(0.03, 0.60, id: 2)], [finger(0.03, 0.50, id: 2)]])
        expect("край: слева вниз", down.first == .began(.left) && abs(distance(down) + 0.10) < 0.0001)
        expect("край: отпустили клавишу", tracker.step([finger(0.03, 0.40, id: 2)], held: false) == .ended(.left)
               && run(&tracker, [[finger(0.03, 0.30, id: 2)], [finger(0.03, 0.20, id: 2)]]).isEmpty)

        tracker = EdgeTracker()
        expect("край: без клавиши ничего", run(&tracker, [[finger(0.95, 0.3)], [finger(0.95, 0.6)]], held: false).isEmpty)
        expect("край: клавишу зажали позже пальца", run(&tracker, [[finger(0.95, 0.7)], [finger(0.95, 0.9)]]).isEmpty)
        expect("край: палец пришёл из середины", run(&tracker, [[], [finger(0.5, 0.5, id: 3)], [finger(0.95, 0.5, id: 3)], [finger(0.95, 0.8, id: 3)]]).isEmpty)
        expect("край: лёгкое касание ничего не меняет", run(&tracker, [[], [finger(0.95, 0.5, id: 4)], [finger(0.951, 0.508, id: 4)], []]) == [.began(.right), .ended(.right)])
        expect("край: палец пошёл вбок", run(&tracker, [[finger(0.95, 0.5, id: 5)], [finger(0.92, 0.505, id: 5)], [finger(0.7, 0.51, id: 5)]]) == [.began(.right), .ended(.right)])
        expect("край: ушёл из полосы", run(&tracker, [[], [finger(0.95, 0.5, id: 6)], [finger(0.95, 0.6, id: 6)], [finger(0.80, 0.7, id: 6)]]).last == .ended(.right))
        expect("край: второй палец отменяет", run(&tracker, [[], [finger(0.95, 0.5, id: 7)], [finger(0.95, 0.6, id: 7), finger(0.5, 0.5, id: 8)], [finger(0.95, 0.7, id: 7)]]) == [.began(.right), .ended(.right)])
        expect("край: два пальца сразу", run(&tracker, [[], [finger(0.95, 0.5, id: 10), finger(0.9, 0.5, id: 11)]]).isEmpty)
        let besidePalm = run(&tracker, [[palm], [palm, finger(0.95, 0.4, id: 12)], [palm, finger(0.95, 0.5, id: 12)], [palm, finger(0.95, 0.6, id: 12)]])
        expect("край: ладонь не мешает и сама не начинает", abs(distance(besidePalm) - 0.10) < 0.0001
               && EdgeTouch(id: 1, x: 0, y: 0, size: 1.5, aspect: 2).isPalm && !EdgeTouch(id: 1, x: 0, y: 0, size: 0.97, aspect: 1.9).isPalm)
        tracker.cancel()
        expect("край: оборванный жест сам не продолжается", tracker.side == nil && run(&tracker, [[palm, finger(0.95, 0.7, id: 12)], [finger(0.95, 0.9, id: 12)]]).isEmpty)

        // Клавиша: левая и правая дают один общий флаг, сочетания не считаются. Биты взяты из пробы на этом Mac.
        let left = CGEventFlags.maskCommand.rawValue | 0x108, right = CGEventFlags.maskCommand.rawValue | 0x110
        expect("край: клавиша", EdgeKey.command.alone(in: left) && EdgeKey.command.alone(in: right) && !EdgeKey.command.alone(in: 0x100)
               && !EdgeKey.command.alone(in: left | CGEventFlags.maskShift.rawValue) && !EdgeKey.option.alone(in: left)
               && EdgeKey.command.alone(in: left | CGEventFlags.maskAlphaShift.rawValue)
               && EdgeKey.fn.alone(in: CGEventFlags.maskSecondaryFn.rawValue) && EdgeKey.control.alone(in: CGEventFlags.maskControl.rawValue))
        expect("край: ⌘C отменяет, набор до ⌘ нет", EdgeRules.otherKey(sinceKeyDown: 0.1, sinceModifier: 0.8) && !EdgeRules.otherKey(sinceKeyDown: 2, sinceModifier: 0.8))

        expect("край: уровень", abs(EdgeRules.level(0.5, moved: 0.1, sensitivity: 1.2) - 0.62) < 0.0001 && EdgeRules.level(0.95, moved: 0.5, sensitivity: 1.2) == 1
               && EdgeRules.level(0.05, moved: -0.5, sensitivity: 1.2) == 0 && EdgeRules.level(1, moved: -0.1, sensitivity: 1) < 0.91
               && EdgeRules.sensitivity(0) < EdgeRules.sensitivity(1) && EdgeRules.sensitivity(9) == EdgeRules.sensitivity(2) && EdgeRules.sensitivity(-1) == EdgeRules.sensitivity(0))
        expect("край: щелчок только на концах", EdgeRules.reachedEnd(from: 0.98, to: 1) && EdgeRules.reachedEnd(from: 0.02, to: 0)
               && !EdgeRules.reachedEnd(from: 1, to: 1) && !EdgeRules.reachedEnd(from: 1, to: 0.98) && !EdgeRules.reachedEnd(from: 0.4, to: 0.5))
        expect("край: баланс каналов", EdgeRules.shares([0.3, 0.3]) == [1, 1] && EdgeRules.shares([0.2, 0.4]) == [0.5, 1] && EdgeRules.shares([0, 0]) == [1, 1] && EdgeRules.shares([0.7]) == [1])
        expect("край: стороны", EdgeControl.at(.right, swapped: false) == .volume && EdgeControl.at(.left, swapped: false) == .brightness
               && EdgeControl.at(.right, swapped: true) == .brightness && EdgeControl.at(.left, swapped: true) == .volume)
        expect("край: раскладка касания", MemoryLayout<MTTouch>.stride == 96)
        expect("край: значки", EdgeReading(control: .volume, level: 0).symbol == "speaker.slash.fill" && EdgeReading(control: .volume, level: 0.5, muted: true).symbol == "speaker.slash.fill"
               && EdgeReading(control: .volume, level: 0.62).percent == "62%" && EdgeReading(control: .brightness, level: nil).percent == "—")

        // Уровень виден, даже если таблетка спрятана, и сразу уступает место, когда жест закончен.
        let prefs = IslandPrefs.shared, before = prefs.hiddenUntil
        prefs.hiddenUntil = .distantFuture
        let suite = "visor-edges-\(UUID().uuidString)"
        if let store = UserDefaults(suiteName: suite) {
            let model = IslandModel(defaults: store)
            let hidden = !IslandLayout.capsuleShown(for: model)
            EdgeLevel.shared.show(EdgeReading(control: .volume, level: 0.5))
            let wide = IslandLayout.wings(for: model).right + IslandLayout.wings(for: model).left == IslandLayout.rightWing
            EdgeLevel.shared.clear()
            expect("край: уровень при спрятанной таблетке", hidden && wide && !IslandLayout.capsuleShown(for: model))
            let off = !model.enabledModules.contains(.trackpad)
            model.setModule(.trackpad, enabled: true)
            expect("край: модуль выключен по умолчанию, в самопроверке не запускается", off && IslandModel(defaults: store).enabledModules.contains(.trackpad)
                   && DevSub(.trackpad) == nil && TrackpadEdges.shared.status == .off)
            let fresh = IslandPrefs(defaults: store)
            let standard = fresh.edgeKey == .command && !fresh.edgeSwap && fresh.edgeSensitivity == 1 && fresh.edgeClick
            fresh.edgeKey = .fn; fresh.edgeSwap = true; fresh.edgeSensitivity = 2; fresh.edgeClick = false
            let saved = IslandPrefs(defaults: store)
            expect("край: настройки сохраняются", standard && saved.edgeKey == .fn && saved.edgeSwap && saved.edgeSensitivity == 2 && !saved.edgeClick)
            store.removePersistentDomain(forName: suite)
        }
        prefs.hiddenUntil = before
    }

    /// Экран первого запуска и остальное из ветки visor-ux.
    private static func uxSelfTest(renderTo directory: String) -> Bool {
        var failed: [String] = []
        func expect(_ name: String, _ ok: Bool) { if !ok { failed.append(name) } }

        // 1. Первый запуск: экран только у новой установки, пока вкладки не выбирали.
        expect("новая установка", Onboarding.isFreshInstall(domain: nil, supportExists: false) && Onboarding.isFreshInstall(domain: [:], supportExists: false)
               && !Onboarding.isFreshInstall(domain: ["island.tab": "media"], supportExists: false) && !Onboarding.isFreshInstall(domain: nil, supportExists: true))
        expect("когда показывать экран", Onboarding.shouldShow(tabsKeyExists: false, pendingFlag: false, done: false, fresh: true)
               && Onboarding.shouldShow(tabsKeyExists: false, pendingFlag: true, done: false, fresh: false)
               && !Onboarding.shouldShow(tabsKeyExists: false, pendingFlag: false, done: false, fresh: false)
               && !Onboarding.shouldShow(tabsKeyExists: true, pendingFlag: true, done: false, fresh: true)
               && !Onboarding.shouldShow(tabsKeyExists: false, pendingFlag: true, done: true, fresh: true))
        expect("карточки и вкладки", Onboarding.tabs(for: ["time"]) == [.agents, .time, .plans] && Onboarding.tabs(for: []) == [.agents]
               && Onboarding.tabs(for: Set(Onboarding.cards.map(\.id))) == Set(IslandTab.allCases))
        expect("службы по вкладкам", TabServices.wanted(lazy: false, pending: false, enabled: [.agents]) == TabServices.gated
               && TabServices.wanted(lazy: true, pending: true, enabled: Set(IslandTab.allCases)).isEmpty
               && TabServices.wanted(lazy: true, pending: false, enabled: [.agents, .media, .time]) == [.media])
        let suite = "visor-ux-test-\(UUID().uuidString)"
        if let store = UserDefaults(suiteName: suite) {
            let fresh = Onboarding(defaults: store)
            fresh.detect(domain: nil, supportExists: false)
            let model = IslandModel(defaults: store)
            let before = fresh.pending && model.enabledTabs == Set(IslandTab.allCases) && store.bool(forKey: Onboarding.Key.pending)
            if let music = Onboarding.cards.first(where: { $0.id == "music" }), let agents = Onboarding.cards.first(where: { $0.id == "agents" }) {
                fresh.toggle(music)
                fresh.toggle(agents) // закреплённая карточка не снимается
            }
            fresh.finish(model: model)
            let saved = Set(store.stringArray(forKey: Onboarding.Key.tabs) ?? [])
            expect("выбор сохраняется", before && !fresh.pending && model.enabledTabs == [.agents, .media] && saved == ["agents", "media"]
                   && store.bool(forKey: Onboarding.Key.done) && !store.bool(forKey: Onboarding.Key.pending))
            // Прежняя установка: настройки уже есть, экран не появляется.
            let old = Onboarding(defaults: store)
            old.detect(domain: ["island.tab": "media"], supportExists: true)
            expect("прежняя установка без экрана", !old.pending)
            let preview = Onboarding(defaults: store)
            preview.detect(domain: nil, supportExists: false)
            if let time = Onboarding.cards.first(where: { $0.id == "time" }) { preview.toggle(time) }
            save(OnboardingPage(model: model, onboarding: preview).frame(width: 832, height: 330).padding(14), to: "\(directory)/onboarding.png")
            store.removePersistentDomain(forName: suite)
        } else {
            failed.append("хранилище для проверки")
        }

        // 2. Ответы агенту из острова: вопрос с вариантами и план.
        let askInput: [String: Any] = ["questions": [
            ["question": "Какой фреймворк?", "header": "Фреймворк", "multiSelect": false,
             "options": [["label": "React", "description": "Библиотека компонентов"], ["label": "Vue", "description": "Прогрессивный фреймворк"]]],
            ["question": "Что добавить?", "header": "Модули", "multiSelect": true,
             "options": [["label": "Тесты"], ["label": "Линтер"], ["label": ""]]],
            ["question": "", "options": [["label": "x"]]], ["question": "Без вариантов", "options": []],
        ]]
        let parsed = AgentCenter.questions(from: askInput)
        expect("разбор вопросов агента", parsed.count == 2 && parsed[0].header == "Фреймворк" && parsed[0].options.map(\.label) == ["React", "Vue"]
               && parsed[0].options[0].detail == "Библиотека компонентов" && !parsed[0].multiSelect
               && parsed[1].multiSelect && parsed[1].options.count == 2 && AgentCenter.questions(from: ["command": "ls"]).isEmpty)
        let askData = try? JSONSerialization.data(withJSONObject: askInput)
        let answered = AgentCenter.answerOutput(input: askData, answers: ["Какой фреймворк?": "React", "Что добавить?": AgentCenter.joined(["Тесты", "Линтер"])])
        let decision = answered.flatMap { (try? JSONSerialization.jsonObject(with: Data($0.utf8))) as? [String: Any] }
            .flatMap { ($0["hookSpecificOutput"] as? [String: Any]) }
        let verdict = decision?["decision"] as? [String: Any]
        let updated = verdict?["updatedInput"] as? [String: Any]
        expect("ответ на вопрос через хук", decision?["hookEventName"] as? String == "PermissionRequest" && verdict?["behavior"] as? String == "allow"
               && (updated?["questions"] as? [[String: Any]])?.count == 4
               && (updated?["answers"] as? [String: String]) == ["Какой фреймворк?": "React", "Что добавить?": "Тесты, Линтер"]
               && AgentCenter.answerOutput(input: askData, answers: [:]) == nil && AgentCenter.answerOutput(input: nil, answers: ["a": "b"]) == nil)
        let planInput: [String: Any] = ["plan": "## План\n1. Вынести вход\n2. Добавить тесты", "planFilePath": "/tmp/plan.md"]
        let planOut = AgentCenter.planOutput(input: try? JSONSerialization.data(withJSONObject: planInput))
            .flatMap { (try? JSONSerialization.jsonObject(with: Data($0.utf8))) as? [String: Any] }
        let planVerdict = (planOut?["hookSpecificOutput"] as? [String: Any])?["decision"] as? [String: Any]
        expect("принятие плана через хук", planVerdict?["behavior"] as? String == "allow"
               && (planVerdict?["updatedInput"] as? [String: Any])?["planFilePath"] as? String == "/tmp/plan.md")
        var ask = AgentPermission(sessionKey: "s", agent: .claude, tool: "AskUserQuestion", summary: "AskUserQuestion", suggestions: nil, reply: HookReply(fd: -1))
        ask.questions = parsed
        save(QuestionCard(permission: ask, more: 1).frame(width: 560).padding(14), to: "\(directory)/agent-question.png")
        var planAsk = AgentPermission(sessionKey: "s", agent: .claude, tool: "ExitPlanMode", summary: "ExitPlanMode", suggestions: nil, reply: HookReply(fd: -1))
        planAsk.plan = planInput["plan"] as? String
        save(PlanCard(permission: planAsk, plan: planAsk.plan ?? "", more: 0).frame(width: 560).padding(14), to: "\(directory)/agent-plan.png")
        // Карточка приложения Claude «Начать в отдельной сессии?»: только start_session с initiation "offer".
        let offerTool = "mcp__ccd_session__start_session"
        expect("карточка новой сессии", AgentCenter.sessionOffer(tool: offerTool, input: ["initiation": "offer", "title": "5 скинов Capy"]) == "5 скинов Capy"
               && AgentCenter.sessionOffer(tool: offerTool, input: ["proposal_id": "task_1", "prompt": "x"]) == nil
               && AgentCenter.sessionOffer(tool: offerTool, input: ["initiation": "user_asked", "title": "x"]) == nil
               && AgentCenter.sessionOffer(tool: "Bash", input: ["initiation": "offer", "title": "x"]) == nil
               && AgentCenter.sessionOffer(tool: offerTool, input: ["initiation": "offer"]) != nil)
        var offered = AgentSession(id: "claude:o", agent: .claude, cwd: "/Users/demo/claude", state: .waiting, tool: nil, updated: Date(), workingSince: nil)
        offered.offer = "5 скинов Capy для Daily Shop"
        save(OfferCard(session: offered).frame(width: 560).padding(14), to: "\(directory)/agent-offer.png")
        expect("доступ к компьютеру отвечают в приложении",
               AgentCenter.appOnlyAccess(tool: "mcp__computer-use__request_access", input: ["apps": ["RobloxStudio", "Finder"]]) == "RobloxStudio, Finder"
               && AgentCenter.appOnlyAccess(tool: "mcp__computer-use__request_full_control", input: [:]) == "request_full_control"
               && AgentCenter.appOnlyAccess(tool: "mcp__ccd_session__start_session", input: ["apps": ["x"]]) == nil
               && AgentCenter.appOnlyAccess(tool: "Bash", input: ["command": "ls"]) == nil)
        var access = offered
        access.offer = "RobloxStudio: Открыть место Turtle World в Roblox Studio, чтобы пересобрать остров"
        access.offerKind = .access
        save(OfferCard(session: access).frame(width: 560).padding(14), to: "\(directory)/agent-access.png")

        // 3. Переход в терминал: программа с окном ищется вверх по родителям процесса агента.
        let parents: [Int32: Int32] = [900: 800, 800: 700, 700: 600, 600: 1, 50: 40, 40: 1]
        let apps: [Int32: String] = [700: "com.googlecode.iterm2", 600: "com.apple.loginwindow"]
        let viaShell = TerminalJump.host(for: 900, parent: { parents[$0] }, app: { apps[$0] })
        let orphan = TerminalJump.host(for: 50, parent: { parents[$0] }, app: { apps[$0] })
        let loop = TerminalJump.host(for: 5, parent: { _ in 5 }, app: { _ in nil })
        expect("программа с окном агента", viaShell == TerminalJump.Host(pid: 700, bundleID: "com.googlecode.iterm2") && orphan == nil && loop == nil)
        expect("выбор вкладки по tty", TerminalJump.script(bundleID: "com.apple.Terminal", tty: "/dev/ttys003")?.contains("tty of t is \"/dev/ttys003\"") == true
               && TerminalJump.script(bundleID: "com.googlecode.iterm2", tty: "/dev/ttys010")?.contains("tty of s is \"/dev/ttys010\"") == true
               && TerminalJump.script(bundleID: "com.mitchellh.ghostty", tty: "/dev/ttys003") == nil
               && TerminalJump.script(bundleID: "com.apple.Terminal", tty: "x\" & (do shell script \"id\")") == nil)
        expect("процесс агента по имени", TerminalJump.looksLikeAgent(.claude, name: "claude", arguments: "")
               && TerminalJump.looksLikeAgent(.gemini, name: "node", arguments: "node /opt/homebrew/bin/gemini")
               && !TerminalJump.looksLikeAgent(.codex, name: "node", arguments: "node server.js")
               && !TerminalJump.looksLikeAgent(.custom, name: "claude", arguments: "")
               && TerminalJump.title(for: "dev.warp.Warp-Stable") == "Warp" && TerminalJump.title(for: nil) == "окно агента")

        // 4. Перевод из основной строки «Инструментов».
        expect("перевод из строки", LineTranslation.request("перевод hello") == "hello" && LineTranslation.request("  Translate  привет мир ") == "привет мир"
               && LineTranslation.request("переведи: good morning") == "good morning" && LineTranslation.request("перевести кошка") == "кошка"
               && LineTranslation.request("перевод") == nil && LineTranslation.request("перевод   ") == nil
               && LineTranslation.request("переводчик hello") == nil && LineTranslation.request("5 миль в км") == nil
               && LineTranslation.request("translate") == nil
               && LineTranslation.autoTarget(for: "привет") == "en" && LineTranslation.autoTarget(for: "hello") == "ru")
        // Расчёты из строки остаются расчётами: перевод включается, только когда строка ничего не посчитала.
        expect("расчёт важнее перевода", ToolsEngine.evaluate("15% от 84 000", rates: RateTable.builtIn, defaultCurrency: "KZT") != nil
               && ToolsEngine.evaluate("перевод hello", rates: RateTable.builtIn, defaultCurrency: "KZT") == nil)

        // 6. Наушники при подключении: модуль выключен по умолчанию, сообщение только о новых.
        let pods = BluetoothDevice(name: "AirPods Pro", connected: true,
                                   batteries: [BluetoothBattery(label: "Левый", percent: 85), BluetoothBattery(label: "Правый", percent: 80), BluetoothBattery(label: "Кейс", percent: 20)])
        let silent = BluetoothDevice(name: "Колонка", connected: true, batteries: [])
        let offline = BluetoothDevice(name: "Sony", connected: false, batteries: [BluetoothBattery(label: "", percent: 50)])
        expect("наушники: новые и текст", HeadphonesWatch.appeared(previous: ["Колонка"], current: ["Колонка", "AirPods Pro"]) == ["AirPods Pro"]
               && HeadphonesWatch.appeared(previous: ["AirPods Pro"], current: ["AirPods Pro"]).isEmpty
               && HeadphonesWatch.appeared(previous: ["AirPods Pro"], current: []).isEmpty
               && HeadphonesWatch.text(name: "AirPods Pro", device: pods) == "AirPods Pro · 80%"
               && HeadphonesWatch.text(name: "Колонка", device: silent) == "Колонка" && HeadphonesWatch.text(name: "X", device: nil) == "X"
               && HeadphonesWatch.match(" airpods pro ", in: [silent, pods])?.name == "AirPods Pro" && HeadphonesWatch.match("Sony", in: [offline]) == nil)
        let moduleSuite = "visor-ux-modules-\(UUID().uuidString)"
        if let store = UserDefaults(suiteName: moduleSuite) {
            let model = IslandModel(defaults: store)
            let offByDefault = !model.enabledModules.contains(.headphones)
            model.setModule(.headphones, enabled: true)
            let stored = IslandModel(defaults: store).enabledModules.contains(.headphones)
            expect("наушники: модуль выключен по умолчанию и не вкладка Dev", offByDefault && stored && DevSub(.headphones) == nil && DevSub(.ports) == .ports)
            store.removePersistentDomain(forName: moduleSuite)
        }
        print("ux: Bluetooth-выходы звука сейчас: \(HeadphonesWatch.bluetoothOutputs().count)")

        edgeSelfTest(expect)

        // 7. Отклик трекпада на запрос разрешения: выключен по умолчанию, молчит в тихие часы.
        expect("отклик трекпада", !SoundEngine.shouldTap(enabled: false, quietHours: false, quietNow: false)
               && SoundEngine.shouldTap(enabled: true, quietHours: false, quietNow: true)
               && SoundEngine.shouldTap(enabled: true, quietHours: true, quietNow: false)
               && !SoundEngine.shouldTap(enabled: true, quietHours: true, quietNow: true)
               && UserDefaults(suiteName: "visor-ux-none-\(UUID().uuidString)")?.bool(forKey: "sound.hapticOnPermission") == false)

        // Кнопка плеера: «играть» на паузе не должна превращаться в плавную паузу (ошибка версий 0.1.11–0.1.15),
        // а команда песне на телефоне выбирается по состоянию до нажатия.
        func song(_ source: MediaSource, playing: Bool?, system: Bool = false, device: String? = nil) -> NowPlaying {
            NowPlaying(source: source, title: "t", artist: "a", album: "", duration: nil, position: nil, artworkURL: nil,
                       isPlaying: playing, fetchedAt: Date(), viaSystem: system, device: device)
        }
        let yandexTab = WebService.all.first { $0.source.id == "web-yandex" }
        expect("кнопка плеера", PlayerController.route(.playPause, track: song(.spotify, playing: false)) == .native(app: "Spotify", fadePause: false)
               && PlayerController.route(.playPause, track: song(.spotify, playing: true)) == .native(app: "Spotify", fadePause: true)
               && PlayerController.route(.next, track: song(.spotify, playing: true)) == .native(app: "Spotify", fadePause: false)
               && PlayerController.route(.playPause, track: song(.appleMusic, playing: nil)) == .native(app: "Music", fadePause: false)
               && PlayerController.route(.playPause, track: song(.spotify, playing: false, device: "iPhone")) == .remote(wasPlaying: false)
               && PlayerController.route(.playPause, track: song(.spotify, playing: true, device: "iPhone")) == .remote(wasPlaying: true)
               && PlayerController.route(.playPause, track: nil) == PlayerController.CommandRoute.none)
        if let yandexTab {
            expect("кнопка плеера: вкладка", PlayerController.route(.playPause, track: song(yandexTab.source, playing: true, system: true)) == .tabFadePause(match: yandexTab.match)
                   && PlayerController.route(.playPause, track: song(yandexTab.source, playing: false, system: true)) == .system
                   && PlayerController.route(.next, track: song(yandexTab.source, playing: true, system: true)) == .system)
        }

        // После нажатия кнопка не мигает: пока плеер стихает и ещё отвечает «играет», показывается пауза.
        let t0 = Date(timeIntervalSince1970: 1_000)
        let pauseHold = PlayerController.CommandHold(sourceID: "spotify", playing: false, until: t0.addingTimeInterval(2))
        let stale = PlayerController.held(true, sourceID: "spotify", hold: pauseHold, now: t0.addingTimeInterval(0.5))
        let caughtUp = PlayerController.held(false, sourceID: "spotify", hold: pauseHold, now: t0.addingTimeInterval(1.1))
        let expired = PlayerController.held(true, sourceID: "spotify", hold: pauseHold, now: t0.addingTimeInterval(2.5))
        let other = PlayerController.held(true, sourceID: "music", hold: pauseHold, now: t0.addingTimeInterval(0.5))
        let unknown = PlayerController.held(nil, sourceID: "spotify", hold: pauseHold, now: t0.addingTimeInterval(0.5))
        expect("кнопка не мигает после нажатия", stale.playing == false && !stale.release && caughtUp.playing == false && caughtUp.release
               && expired.playing == true && expired.release && other.playing == true && !other.release
               && unknown.playing == nil && PlayerController.held(true, sourceID: "spotify", hold: nil, now: t0).playing == true)
        let quickFade = PlayerController.fadePauseScript("Spotify", steps: PlayerController.manualFade.steps, pause: PlayerController.manualFade.pause)
        expect("затухание по кнопке короче", quickFade.contains("repeat with i from 1 to 5") && quickFade.contains("div 25") && quickFade.contains("delay 0.04")
               && PlayerController.fadePauseScript("Spotify").contains("repeat with i from 1 to 10")
               // Громкость возвращается только после тишины: иначе остаток звука после паузы звучал на полной громкости.
               && quickFade.contains("if player state is not playing then exit repeat")
               && quickFade.components(separatedBy: "exit repeat").last.map { tail in
                   tail.range(of: "delay \(PlayerController.restoreDelay)").map { delay in
                       tail.range(of: "set sound volume to v").map { delay.upperBound <= $0.lowerBound } ?? false
                   } ?? false
               } ?? false
               && PlayerController.restoreDelay >= 0.5
               && PlayerController.holdSeconds(for: .remote(wasPlaying: true)) == 5
               && PlayerController.holdSeconds(for: .native(app: "Spotify", fadePause: true)) > PlayerController.manualFade.total
               && PlayerController.holdSeconds(for: .none) == 0)

        // Отчёт агента: цифры из git, тесты из журнала Claude Code, строка на двух языках.
        let stats = AgentReports.numstat("12\t3\tSources/A.swift\n-\t-\tlogo.png\n0\t7\tREADME.md\nмусор\n")
        let journal = [
            #"{"message":{"content":[{"type":"tool_use","id":"t1","name":"Bash","input":{"command":"npm test"}}]}}"#,
            #"{"message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true}]}}"#,
            #"{"message":{"content":[{"type":"tool_use","id":"t2","name":"Bash","input":{"command":"ls -la"}}]}}"#,
            #"{"message":{"content":[{"type":"tool_result","tool_use_id":"t2","is_error":true}]}}"#,
            #"{"message":{"content":[{"type":"tool_use","id":"t3","name":"Bash","input":{"command":"swift test --parallel"}}]}}"#,
            #"{"message":{"content":[{"type":"tool_result","tool_use_id":"t3","content":"ok"}]}}"#,
        ].joined(separator: "\n")
        let failedOnly = journal.split(separator: "\n").prefix(4).joined(separator: "\n")
        let report = AgentReport(files: 4, insertions: 120, deletions: 30, tests: true)
        expect("отчёт агента", stats.files == 3 && stats.insertions == 12 && stats.deletions == 10
               && AgentReports.testsPassed(transcript: journal) == true && AgentReports.testsPassed(transcript: failedOnly) == false
               && AgentReports.testsPassed(transcript: "") == nil
               && AgentReports.isTestCommand("pnpm run test") && AgentReports.isTestCommand("xcodebuild -scheme App test")
               && !AgentReports.isTestCommand("git status") && !AgentReports.isTestCommand("cat latest.txt")
               && report.text(russian: true) == "Готово: 4 файла, +120 −30, тесты прошли"
               && report.text(russian: false) == "Done: 4 files, +120 −30, tests passed"
               && AgentReport(files: 1, insertions: 2, deletions: 0, tests: nil).text(russian: true) == "Готово: 1 файл, +2 −0"
               && AgentReport(files: 11, insertions: 0, deletions: 5, tests: false).text(russian: true) == "Готово: 11 файлов, +0 −5, тесты упали"
               && AgentReports.filesWord(22, russian: true) == "файла" && AgentReports.filesWord(25, russian: true) == "файлов")
        // Журнал читается кусками: строка на стыке кусков цела, недописанная ждёт, дочитывается только новое, перезапись замечается.
        let journalURL = FileManager.default.temporaryDirectory.appendingPathComponent("visor-journal-\(UUID().uuidString).jsonl")
        defer { try? FileManager.default.removeItem(at: journalURL) }
        func journalLines(_ offset: UInt64) -> (lengths: [Int], end: UInt64?) {
            var lengths: [Int] = []
            let end = JournalReader.lines(of: journalURL.path, from: offset) { lengths.append($0.count) }
            return (lengths, end)
        }
        let longLine = String(repeating: "x", count: JournalReader.chunk * 2 + 17)
        try? Data("ab\n\(longLine)\nhalf".utf8).write(to: journalURL)
        let firstRead = journalLines(0)
        try? Data("ab\n\(longLine)\nhalf done\n".utf8).write(to: journalURL)
        let secondRead = journalLines(firstRead.end ?? 0)
        func fileTests(_ text: String) -> Bool? {
            try? Data(text.utf8).write(to: journalURL)
            let done = DispatchSemaphore(value: 0)
            nonisolated(unsafe) var result: Bool?
            let path = journalURL.path
            Task.detached { result = await AgentReports.TestJournal.shared.testsPassed(path: path); done.signal() }
            done.wait()
            return result
        }
        let failedJournal = failedOnly + "\n", passedJournal = journal + "\n"
        expect("журнал по частям", firstRead.lengths == [2, longLine.utf8.count] && secondRead.lengths == [9]
               && journalLines(secondRead.end ?? 0).lengths.isEmpty && JournalReader.lines(of: "/нет/файла", from: 0, { _ in }) == nil
               && fileTests(failedJournal) == false && fileTests(passedJournal) == true && fileTests(failedJournal) == false
               && AgentReports.isTestCommand("NPM TEST") && AgentReports.isTestCommand("make check") && !AgentReports.isTestCommand("make checkout"))
        // Живой отчёт по самому репозиторию Visor (справка, не проверка).
        let repo = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().path
        let liveReport = DispatchSemaphore(value: 0)
        var liveText = "нет"
        Task { @MainActor in
            liveText = await AgentReports.make(cwd: repo, transcriptPath: nil)?.text() ?? "нет изменений"
            liveReport.signal()
        }
        while liveReport.wait(timeout: .now() + 0.05) == .timedOut { RunLoop.current.run(until: Date().addingTimeInterval(0.05)) }
        print("ux: отчёт по папке Visor: \(liveText)")
        // Telegram: кнопки, разбор ответов бота и тексты на двух языках.
        let askID = UUID()
        let updatesJSON = #"{"ok":true,"result":[{"update_id":7,"message":{"message_id":1,"chat":{"id":42},"text":"/start"}},{"update_id":8,"callback_query":{"id":"cb","data":"a:"# + askID.uuidString + #"","message":{"message_id":5,"chat":{"id":42}}}}]}"#
        let tg = TelegramRelay.parseUpdates(Data(updatesJSON.utf8))
        expect("telegram", TelegramRelay.parseCallback(TelegramRelay.callbackData(askID, allow: true)).map { $0.id == askID && $0.allow } == true
               && TelegramRelay.parseCallback(TelegramRelay.callbackData(askID, allow: false))?.allow == false
               && TelegramRelay.parseCallback("x:" + askID.uuidString) == nil && TelegramRelay.parseCallback("a:не-uuid") == nil
               && tg.next == 9 && tg.updates == [.message(chat: 42, text: "/start"), .callback(id: "cb", chat: 42, messageID: 5, data: "a:" + askID.uuidString)]
               && TelegramRelay.parseUpdates(Data(#"{"ok":false}"#.utf8)).updates.isEmpty
               && TelegramRelay.permissionText(agent: "Claude Code", project: "visor", summary: "Bash · rm -rf build", russian: true) == "Claude Code просит разрешение · visor\nBash · rm -rf build"
               && TelegramRelay.doneText(agent: "Codex", project: "site", report: nil, russian: false) == "Codex finished · site"
               && TelegramRelay.doneText(agent: "Codex", project: "site", report: "Done: 1 file, +2 −0", russian: false) == "Codex finished · site\nDone: 1 file, +2 −0")
        // Расход: строки журналов, цена по тарифам, итоги за сегодня и неделю, подписи на двух языках.
        let claudeJSON = #"{"timestamp":"2026-12-12T08:00:00.000Z","cwd":"/Users/demo/visor","requestId":"r1","message":{"id":"m1","model":"claude-opus-5-5","usage":{"input_tokens":1000000,"output_tokens":100000,"cache_creation_input_tokens":200000,"cache_read_input_tokens":1000000,"cache_creation":{"ephemeral_1h_input_tokens":100000}}}}"#
        let parsedLine = UsageStats.claudeLine(Substring(claudeJSON), session: "s1")
        let codexJSON = [#"{"timestamp":"2026-12-12T07:00:00Z","type":"turn_context","payload":{"model":"gpt-5-codex","cwd":"/Users/demo/site"}}"#,
                         #"{"timestamp":"2026-12-12T07:01:00Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":5000,"cached_input_tokens":4000,"output_tokens":300}}}}"#].joined(separator: "\n")
        let codexEntries = UsageStats.codexLines(codexJSON, session: "c1")
        let usageNow = UsageStats.date("2026-12-12T12:00:00Z") ?? Date()
        var usageCalendar = Calendar(identifier: .gregorian)
        usageCalendar.timeZone = TimeZone(identifier: "UTC") ?? .current
        let old = UsageEntry(date: usageNow.addingTimeInterval(-10 * 86400), agent: .claude, session: "old", project: "x", model: "claude-opus-5-5",
                             input: 9, output: 9, cacheWrite: 0, cacheRead: 0, cacheWriteHour: 0)
        let usage = UsageStats.summarize((parsedLine.map { [$0.entry] } ?? []) + codexEntries + [old], now: usageNow, calendar: usageCalendar, russian: true)
        // 1 млн входа × $4 + 0,1 млн выхода × $20 + 0,1 млн записи на 5 мин × $5 + 0,1 млн на час × $8 + 1 млн чтения × $0,20 = $7,50
        let opusCost = parsedLine.flatMap { UsageStats.cost(of: $0.entry) } ?? 0
        expect("расход по дням", parsedLine?.id == "m1" && parsedLine?.entry.project == "visor" && abs(opusCost - 7.5) < 0.0001
               && codexEntries.count == 1 && codexEntries.first?.input == 1000 && codexEntries.first?.cacheRead == 4000 && codexEntries.first?.model == "gpt-5-codex"
               && UsageStats.cost(of: codexEntries[0]) == nil
               && usage.today.tokens == 2_300_000 + 5_300 && abs((usage.today.cost ?? 0) - 7.5) < 0.0001 && usage.week.tokens == usage.today.tokens
               && usage.agents.map(\.title) == ["Claude Code", "Codex"] && usage.agents.last?.cost == nil
               && usage.sessions.first?.title == "visor" && usage.sessions.count == 2
               && UsageStats.tokensText(1_234_567, russian: true) == "1,2 млн" && UsageStats.tokensText(340_000, russian: false) == "340K"
               && UsageStats.tokensText(950, russian: true) == "950" && UsageStats.costText(7.5) == "≈ $7.50" && UsageStats.costText(nil) == "—"
               && UsageStats.claudeLine(Substring(#"{"type":"user","message":{"content":"hi"}}"#), session: "s") == nil)
        let usageStarted = Date()
        let realUsage = UsageStats.summarize(UsageStats.load(), now: Date())
        print(String(format: "ux: журналы расхода прочитаны за %.1f с", Date().timeIntervalSince(usageStarted)))
        print("ux: расход сегодня \(UsageStats.tokensText(realUsage.today.tokens)) \(UsageStats.costText(realUsage.today.cost)), за 7 дней \(UsageStats.tokensText(realUsage.week.tokens)) \(UsageStats.costText(realUsage.week.cost))")
        // Фокус с Pomodoro: метка, отвлекающая вкладка, частота напоминаний, итог дня на двух языках, учёт помидоров.
        let yt = SiteTab(service: "YouTube", symbol: "", tint: 0, title: "t", key: "k", active: true)
        let hiddenTT = SiteTab(service: "TikTok", symbol: "", tint: 0, title: "t", key: "k2", active: false)
        let twitch = SiteTab(service: "Twitch", symbol: "", tint: 0, title: "t", key: "k3", active: true)
        var utc = Calendar(identifier: .gregorian)
        utc.timeZone = TimeZone(identifier: "UTC") ?? .current
        let evening = Date(timeIntervalSince1970: 1_797_111_000), noon = Date(timeIntervalSince1970: 1_797_076_800) // 12.12.2026 21:30 и 12:00 UTC
        let day = DayRecord(pomodoros: 4, focusMinutes: 100, distractedSeconds: 330)
        expect("фокус с помидором", FocusGuard.isFocus(label: "Фокус") && FocusGuard.isFocus(label: "Focus") && !FocusGuard.isFocus(label: "Перерыв")
               && FocusGuard.distraction(in: [hiddenTT, twitch, yt]) == "YouTube" && FocusGuard.distraction(in: [hiddenTT, twitch]) == nil
               && FocusGuard.shouldRemind(now: noon, last: noon.addingTimeInterval(-181)) && !FocusGuard.shouldRemind(now: noon, last: noon.addingTimeInterval(-60))
               && FocusGuard.summaryText(day, russian: true) == "Итог дня: 4 помидора, 1 ч 40 мин фокуса, 6 мин в соцсетях"
               && FocusGuard.summaryText(DayRecord(pomodoros: 1, focusMinutes: 25, distractedSeconds: 0), russian: false) == "Today: 1 focus session, 25 min focused, no social media"
               && FocusGuard.summaryText(DayRecord(), russian: true) == nil
               && FocusGuard.reminderText(site: "TikTok", russian: true) == "Идёт помидор · отложите TikTok"
               && FocusGuard.summaryDue(now: evening, lastShownDay: nil, calendar: utc) && !FocusGuard.summaryDue(now: noon, lastShownDay: nil, calendar: utc)
               && !FocusGuard.summaryDue(now: evening, lastShownDay: "2026-12-12", calendar: utc)
               && FocusGuard.pomodorosWord(11, russian: true) == "помидоров" && FocusGuard.pomodorosWord(21, russian: true) == "помидор")
        let statsSuite = "visor-ux-stats-\(UUID().uuidString)"
        if let store = UserDefaults(suiteName: statsSuite) {
            let stats = DayStats(defaults: store)
            stats.addPomodoro(minutes: 25, at: noon)
            stats.addPomodoro(minutes: 25, at: noon)
            stats.addDistraction(seconds: 40, at: noon)
            let reloaded = DayStats(defaults: store).days[DayStats.dayKey(noon)]
            expect("итоги дня сохраняются", reloaded == DayRecord(pomodoros: 2, focusMinutes: 50, distractedSeconds: 40))
            store.removePersistentDomain(forName: statsSuite)
        }

        // Недельная карточка: итоги 7 дней, подписи на двух языках и сама картинка.
        var cardCalendar = Calendar(identifier: .gregorian)
        cardCalendar.timeZone = TimeZone(identifier: "UTC") ?? .current
        let cardEnd = Date(timeIntervalSince1970: 1_797_076_800) // 12.12.2026 12:00 UTC
        let cardDays = [DayRecord(pomodoros: 3, focusMinutes: 75, agentSeconds: 3_600), DayRecord(pomodoros: 2, focusMinutes: 50, agentSeconds: 41_400)]
        let cardSongs: [(artist: String, date: Date)] = [("Kanye West", cardEnd), ("Kanye West", cardEnd.addingTimeInterval(-86400)), ("Drake", cardEnd),
                                                         ("Old", cardEnd.addingTimeInterval(-9 * 86400))]
        let week = WeeklyCards.summary(days: cardDays, songs: cardSongs, end: cardEnd, calendar: cardCalendar)
        expect("недельная карточка", week.agentSeconds == 45_000 && week.pomodoros == 5 && week.focusMinutes == 125 && week.songs == 3
               && week.topArtist == "Kanye West" && WeeklyCards.hours(45_000, russian: true) == "12 ч 30 мин" && WeeklyCards.hours(3_600, russian: false) == "1 h"
               && WeeklyCards.range(week.start, week.end, russian: true, calendar: cardCalendar) == "6–12 декабря"
               && WeeklyCards.range(week.start, week.end, russian: false, calendar: cardCalendar) == "Dec 6–12"
               && WeeklyCards.range(cardEnd.addingTimeInterval(-15 * 86400), cardEnd, russian: true, calendar: cardCalendar) == "27 ноября – 12 декабря"
               && WeeklyCards.songsCaption(week, russian: true) == "песни · чаще всех Kanye West"
               && WeeklyCards.pomodoroCaption(week, russian: true) == "помидоров · 2 ч 5 мин фокуса"
               && WeeklyCards.songsCaption(week, russian: false) == "songs · most played Kanye West"
               && WeeklyCards.word(21, "песня", "песни", "песен") == "песня" && WeeklyCards.word(12, "песня", "песни", "песен") == "песен")
        save(WeeklyCardView(week: week, russian: true).frame(width: 1080, height: 1350), to: "\(directory)/weekly-card.png")
        let agentSuite = "visor-ux-agent-\(UUID().uuidString)"
        if let store = UserDefaults(suiteName: agentSuite) {
            let stats = DayStats(defaults: store)
            stats.addAgentWork(seconds: 600, at: cardEnd)
            stats.addAgentWork(seconds: -5, at: cardEnd)
            expect("время агентов в итогах дня", DayStats(defaults: store).record(for: cardEnd).agentSeconds == 600 && DayStats.isFocusLabel("Focus 25") && !DayStats.isFocusLabel("Break"))
            store.removePersistentDomain(forName: agentSuite)
        }

        // Команда visor и адреса visor://: без ключа ничего не делается, значения проверяются.
        func cli(_ text: String) -> URL { URL(string: text) ?? URL(fileURLWithPath: "/") }
        expect("команда visor", VisorCommand.parse(cli("visor://notify?text=%D0%A1%D0%B1%D0%BE%D1%80%D0%BA%D0%B0%20%D0%B3%D0%BE%D1%82%D0%BE%D0%B2%D0%B0&key=k1"), key: "k1") == .notify("Сборка готова")
               && VisorCommand.parse(cli("visor://notify?text=hi&key=wrong"), key: "k1") == nil
               && VisorCommand.parse(cli("visor://notify?text=hi"), key: "k1") == nil
               && VisorCommand.parse(cli("visor://notify?text=hi&key=k1"), key: nil) == nil
               && VisorCommand.parse(cli("visor://notify?text=%20&key=k1"), key: "k1") == nil
               && VisorCommand.parse(cli("visor://pomodoro?key=k1"), key: "k1") == .pomodoro(minutes: 25)
               && VisorCommand.parse(cli("visor://pomodoro?minutes=50&key=k1"), key: "k1") == .pomodoro(minutes: 50)
               && VisorCommand.parse(cli("visor://pomodoro?minutes=999&key=k1"), key: "k1") == nil
               && VisorCommand.parse(cli("visor://awake?hours=2&key=k1"), key: "k1") == .awake(hours: 2)
               && VisorCommand.parse(cli("visor://awake?hours=30&key=k1"), key: "k1") == nil
               && VisorCommand.parse(cli("visor://shutdown?key=k1"), key: "k1") == nil
               && VisorCommand.parse(cli("https://notify?text=hi&key=k1"), key: "k1") == nil
               && VisorCommand.awakeSeconds(hours: 2) == 7_200 && VisorCommand.awakeSeconds(hours: 0.01) == 300 && VisorCommand.awakeSeconds(hours: 1.04) == 3_600
               && VisorCLI.script.hasPrefix("#!/bin/sh") && VisorCLI.script.contains("visor://notify?text="))
        // Следующее задание агенту: одна строка, скрипты только для Terminal и iTerm2, текст передаётся аргументом.
        expect("следующее задание", NextTask.clean("  поправь тесты\nи README  ") == "поправь тесты и README" && NextTask.clean("   ").isEmpty
               && NextTask.clean(String(repeating: "а", count: 3000)).count == 2000
               && NextTask.script(bundleID: "com.apple.Terminal")?.contains("do script message in t") == true
               && NextTask.script(bundleID: "com.googlecode.iterm2")?.contains("write text message") == true
               && NextTask.script(bundleID: "com.mitchellh.ghostty") == nil && NextTask.script(bundleID: "dev.warp.Warp-Stable") == nil
               && NextTask.script(bundleID: "com.apple.Terminal")?.contains("on run argv") == true
               && NextTask.sentText(project: "visor", russian: true) == "Следующее задание отправлено · visor")
        let queueSuite = "visor-ux-queue-\(UUID().uuidString)"
        AgentCenter.shared.queueTask("  запусти тесты \n ", for: queueSuite)
        let queued = AgentCenter.shared.queuedTasks[queueSuite]
        AgentCenter.shared.queueTask("   ", for: queueSuite)
        let cleared = AgentCenter.shared.queuedTasks[queueSuite] == nil
        AgentCenter.shared.queueTask("x", for: queueSuite)
        AgentCenter.shared.cancelTask(for: queueSuite)
        expect("очередь заданий", queued == "запусти тесты" && cleared && AgentCenter.shared.queuedTasks[queueSuite] == nil)

        // Живая справка (не проверка): у скольких настоящих сессий Claude Code на этом Mac находится окно.
        let live = ClaudeSessionFiles.scan().map { entry -> String in
            let session = AgentSession(id: "claude:\(entry.sessionID)", agent: .claude, cwd: entry.cwd, state: .done, tool: nil, updated: Date())
            guard let found = TerminalJump.host(for: session) else { return "нет" }
            return "\(found.host.bundleID)\(found.tty == nil ? "" : " +tty")"
        }
        print("ux: окна живых сессий Claude Code: \(live.isEmpty ? "сессий нет" : live.joined(separator: ", "))")

        // Остров, снятый с выреза, стоит только у краёв: ближайший край, место вдоль него, раскрытие внутрь экрана.
        let dockArea = NSRect(x: 0, y: 70, width: 1512, height: 875)
        let lying = CGSize(width: 150, height: 36), standing = CGSize(width: 44, height: 92), openSize = CGSize(width: 860, height: 380)
        let atRight = EdgeDock.closedFrame(edge: .right, along: 0, size: standing, in: dockArea)
        let atBottom = EdgeDock.closedFrame(edge: .bottom, along: 1, size: lying, in: dockArea)
        let atTop = EdgeDock.closedFrame(edge: .top, along: 0.5, size: lying, in: dockArea)
        let openRight = EdgeDock.openFrame(edge: .right, closed: atRight, size: openSize, in: dockArea)
        let openBottom = EdgeDock.openFrame(edge: .bottom, closed: atBottom, size: openSize, in: dockArea)
        let openTop = EdgeDock.openFrame(edge: .top, closed: atTop, size: openSize, in: dockArea)
        // Окно шире капсулы: капсула в нём на той же доле, и на экране она там же, где стояла бы в окне по размеру.
        let share = 0.3
        let wide = EdgeDock.closedFrame(edge: .bottom, along: share, size: CGSize(width: 210, height: 36), in: dockArea)
        let tight = EdgeDock.closedFrame(edge: .bottom, along: share, size: lying, in: dockArea)
        // Край по треугольникам из диагоналей экрана, в каком курсор. У левого верхнего угла широкого экрана это левый
        // край, хотя до верхнего ближе в точках: (200, 800) ниже диагонали из верхнего левого угла.
        let wholeScreen = NSRect(x: 0, y: 0, width: 1512, height: 982)
        expect("остров у края: треугольники экрана",
               EdgeDock.triangle(of: CGPoint(x: 100, y: 500), in: wholeScreen) == .left && EdgeDock.triangle(of: CGPoint(x: 1400, y: 500), in: wholeScreen) == .right
               && EdgeDock.triangle(of: CGPoint(x: 756, y: 900), in: wholeScreen) == .top && EdgeDock.triangle(of: CGPoint(x: 756, y: 120), in: wholeScreen) == .bottom
               && EdgeDock.triangle(of: CGPoint(x: 200, y: 800), in: wholeScreen) == .left
               && EdgeDock.triangle(of: CGPoint(x: 400, y: 800), in: wholeScreen) == .top
               && EdgeDock.triangle(of: CGPoint(x: 1300, y: 150), in: wholeScreen) == .right
               && EdgeDock.triangle(of: CGPoint(x: 1100, y: 150), in: wholeScreen) == .bottom
               && EdgeDock.target(center: CGPoint(x: 300, y: 800), pointer: CGPoint(x: 200, y: 800), area: dockArea, bounds: wholeScreen,
                                  home: .null, lying: lying, standing: standing).edge == .left)
        expect("остров у края: место и раскрытие",
               atRight == NSRect(x: 1460, y: 845, width: 44, height: 92) && atBottom == NSRect(x: 1354, y: 78, width: 150, height: 36)
               && atTop.maxY == 937 && atTop.midX == 756
               && EdgeDock.along(center: CGPoint(x: atBottom.midX, y: atBottom.midY), edge: .bottom, size: lying, in: dockArea) == 1
               && EdgeDock.along(center: CGPoint(x: atRight.midX, y: atRight.midY), edge: .right, size: standing, in: dockArea) == 0
               && EdgeDock.along(center: CGPoint(x: 756, y: 300), edge: .bottom, size: lying, in: dockArea) == 0.5
               && abs(wide.minX + share * 60 - tight.minX) < 0.001
               && openRight.maxX == 1504 && openRight.maxY == 937 && openBottom.minY == 78 && openBottom.maxX == 1504
               && openTop.maxY == 937 && openTop.midX == 756)
        expect("магнит края и подсветка",
               EdgeDock.pulled(0) == 0 && EdgeDock.pulled(36) == 18 && EdgeDock.pulled(72) == 72 && EdgeDock.pulled(200) == 200 && EdgeDock.pulled(-10) == -10
               && EdgeDock.magnetized(center: CGPoint(x: 119, y: 500), edge: .left, pill: lying, in: dockArea) == CGPoint(x: 101, y: 500)
               && EdgeDock.magnetized(center: CGPoint(x: 700, y: 500), edge: .left, pill: lying, in: dockArea) == CGPoint(x: 700, y: 500)
               && EdgeDock.magnetized(center: CGPoint(x: 700, y: 96 + 36), edge: .bottom, pill: lying, in: dockArea) == CGPoint(x: 700, y: 96 + 18)
               && EdgeDock.glow(distance: 0) == 1 && EdgeDock.glow(distance: 110) == 0.5 && EdgeDock.glow(distance: 500) == 0.3
               && EdgeDock.ease(0) == 0 && EdgeDock.ease(1) == 1 && EdgeDock.ease(0.5) == 0.875)
        let dockHome = NSRect(x: 620, y: 945, width: 384, height: 37)
        let overHome = EdgeDock.target(center: CGPoint(x: 700, y: 960), area: dockArea, home: dockHome, lying: lying, standing: standing)
        let belowHome = EdgeDock.target(center: CGPoint(x: 700, y: 600), area: dockArea, home: dockHome, lying: lying, standing: standing)
        let nearRight = EdgeDock.target(center: CGPoint(x: 1450, y: 500), area: dockArea, home: dockHome, lying: lying, standing: standing)
        let otherScreen = EdgeDock.target(center: CGPoint(x: 700, y: 960), area: dockArea, home: .null, lying: lying, standing: standing)
        expect("куда встанет остров: край или вырез",
               overHome.home && overHome.slot == dockHome
               && !belowHome.home && belowHome.edge == .top && belowHome.slot.size == lying && belowHome.slot.midX == 700
               && !nearRight.home && nearRight.edge == .right && nearRight.slot.size == standing && nearRight.slot.maxX == 1504
               && abs(nearRight.slot.midY - 500) < 0.001 && abs(nearRight.strength - (1 - 62.0 / 220)) < 0.001
               && !otherScreen.home && otherScreen.edge == .top
               && DockHighlight.local(NSRect(x: 100, y: 70, width: 50, height: 36), in: NSRect(x: 0, y: 0, width: 1512, height: 982))
                  == CGRect(x: 100, y: 876, width: 50, height: 36))
        // Место из 0.1.18 (где угодно на экране) один раз переезжает к ближайшему краю.
        let dockSuite = "com.beksultan.visor.snapshot.dock"
        UserDefaults(suiteName: dockSuite)?.removePersistentDomain(forName: dockSuite)
        let dockDefaults = UserDefaults(suiteName: dockSuite) ?? .standard
        dockDefaults.set(try? JSONEncoder().encode(LegacyIslandPosition(screen: "s", x: 205, top: 445)), forKey: IslandPrefs.legacyPositionKey)
        let moved = IslandPrefs.loadPosition(defaults: dockDefaults) { _ in CGSize(width: 1512, height: 982) }
        let again = IslandPrefs.loadPosition(defaults: dockDefaults) { _ in nil }
        expect("место из 0.1.18 переезжает к краю",
               moved?.edge == .left && moved?.screen == "s" && abs((moved?.along ?? 0) - 437.0 / 930) < 0.001 && again == moved
               && dockDefaults.data(forKey: IslandPrefs.legacyPositionKey) == nil)
        dockDefaults.removePersistentDomain(forName: dockSuite)
        expect("без сохранённого места остров на вырезе", IslandPrefs.loadPosition(defaults: dockDefaults) == nil)

        // Остров в руке: окно сжимается до капсулы сразу, хотя его содержимое ещё прежнее (во всю длину выреза),
        // и капсула у края измеряется: лежачая по содержимому, стоячая вертикальная.
        let handModel = IslandModel(defaults: dockDefaults)
        let handPanel = IslandPanel(contentRect: NSRect(x: 0, y: 0, width: 384, height: 37), styleMask: [.borderless, .nonactivatingPanel],
                                    backing: .buffered, defer: false)
        handPanel.contentView = IslandController.host(ClosedIsland(model: handModel, notchWidth: 180, rowHeight: 37))
        // Окно должно быть на экране, как настоящее: только тогда SwiftUI ставит ему свои ограничения размера. Оно прозрачное.
        handPanel.alphaValue = 0
        handPanel.ignoresMouseEvents = true
        handPanel.orderFrontRegardless()
        RunLoop.main.run(until: Date().addingTimeInterval(0.15))
        handModel.floating = true
        handPanel.setFrame(NSRect(x: 0, y: 0, width: 210, height: 36), display: true)
        RunLoop.main.run(until: Date().addingTimeInterval(0.25))
        handPanel.layoutIfNeeded()
        let inHand = handPanel.frame.size
        let lyingMeasured = handModel.pillSize, lyingFlag = handModel.pillVertical
        handModel.dockEdge = DockEdge.right
        handPanel.setFrame(NSRect(x: 0, y: 0, width: 44, height: 112), display: true)
        RunLoop.main.run(until: Date().addingTimeInterval(0.25))
        handPanel.layoutIfNeeded()
        // Настоящее окно острова берут с выреза, ведут и отпускают: в руке оно сразу капсула, а не полоса во всю длину выреза,
        // идёт за курсором на каждом шаге и после отпускания долетает до своего края.
        let probe = IslandController.shared.dragProbe()
        print("ux: остров с выреза: ширина \(Int(probe.home)), в руке \(probe.sizes.map { "\(Int($0.width))×\(Int($0.height))" }), шагов \(probe.steps), "
              + "капсула \(probe.pill), встал \(probe.placed) \(probe.position.map { "\($0.edge.rawValue) \(String(format: "%.2f", $0.along))" } ?? "на вырез"), "
              + "окно \(probe.landed), ждали \(probe.expected)")
        expect("остров в руке капсула, а не полоса во всю длину",
               probe.home > 300 && probe.sizes.count == 8 && probe.sizes.suffix(5).allSatisfy { $0.width <= 216 && $0.height == EdgeDock.thickness }
               && probe.pill.width >= 56 && probe.pill.width < 200)
        print("ux: Esc при перетаскивании: вернулся \(probe.escReturned), записал место \(probe.escPlaced), дальше не едет \(probe.escIgnoresDrag)")
        expect("Esc возвращает остров на прежнее место", probe.escReturned && !probe.escPlaced && probe.escIgnoresDrag)
        expect("остров идёт за курсором и встаёт к краю",
               !probe.clickStartsDrag && probe.steps >= 6 && probe.placed
               && abs(probe.landed.minX - probe.expected.minX) < 1 && abs(probe.landed.minY - probe.expected.minY) < 1)
        print("ux: капсула в руке \(inHand), лежачая \(lyingMeasured), стоячая \(handModel.pillSize)")
        expect("остров в руке сжимается до капсулы", inHand == CGSize(width: 210, height: 36))
        expect("капсула у края по размеру содержимого",
               !lyingFlag && lyingMeasured.height == EdgeDock.thickness && lyingMeasured.width >= 56 && lyingMeasured.width < 210
               && handModel.pillVertical && handModel.pillSize.width == EdgeDock.verticalWidth
               && handModel.pillSize.height >= EdgeDock.verticalWidth && handModel.pillSize.height <= EdgeDock.verticalLength)
        handPanel.close()
        dockDefaults.removePersistentDomain(forName: dockSuite)

        // Язык: прежние установки остаются на русском, новые следуют системе, выбор в настройках не трогается.
        expect("язык прежних установок", AppLanguage.migrationChoice(domain: ["island.tab": "media"], supportExists: false, migrated: false) == .russian
               && AppLanguage.migrationChoice(domain: nil, supportExists: true, migrated: false) == .russian
               && AppLanguage.migrationChoice(domain: nil, supportExists: false, migrated: false) == nil
               && AppLanguage.migrationChoice(domain: ["language.migrated": true], supportExists: false, migrated: false) == nil
               && AppLanguage.migrationChoice(domain: ["island.tab": "media", "AppleLanguages": ["en"]], supportExists: true, migrated: false) == nil
               && AppLanguage.migrationChoice(domain: ["island.tab": "media"], supportExists: true, migrated: true) == nil
               && Onboarding.isFreshInstall(domain: ["language.migrated": true, "AppleLanguages": ["en"]], supportExists: false))
        print("ux: язык интерфейса в этом запуске: \(Bundle.main.preferredLocalizations.first ?? "?"), сохранён: \(AppLanguage.saved)")

        if !failed.isEmpty { print("ux: не прошли — " + failed.joined(separator: "; ")) }
        return failed.isEmpty
    }

    private static func save<V: View>(_ view: V, to path: String) {
        let framed = ZStack(alignment: .top) {
            Color(white: 0.16)
            view
        }
        .environment(\.colorScheme, .dark)
        .environment(\.snapshotMode, true)
        let renderer = ImageRenderer(content: framed)
        renderer.scale = 2
        guard let image = renderer.cgImage else { return }
        let rep = NSBitmapImageRep(cgImage: image)
        try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
    }
}

/// Где в снимке стоит строка иконок шапки: под вырезом.
private func rowHeightHint(_ row: CGFloat) -> CGFloat { row + 4 }
