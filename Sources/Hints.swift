import AppKit
import SwiftUI

/// Подсказка при наведении: название, что делает и какой клавишей.
/// Обычный `.help` в окне острова почти не виден: окно неактивное, и macOS показывает такие подсказки
/// с большой задержкой или не показывает вовсе. Поэтому подсказку рисует сам остров.
struct Hint: Equatable {
    var title: String
    var detail: String?
    var keys: [String] = []
}

/// Одна подсказка на весь остров. Первая появляется после короткой паузы, чтобы не мигать при случайном проходе мышью,
/// следующие, пока курсор идёт по соседним кнопкам, сразу.
@MainActor @Observable
final class HintCenter {
    static let shared = HintCenter()

    struct Shown: Equatable {
        let owner: UUID
        let hint: Hint
        let rect: CGRect
    }

    private(set) var shown: Shown?

    @ObservationIgnored private var pending: Task<Void, Never>?
    @ObservationIgnored private var lastHidden = Date.distantPast
    @ObservationIgnored private var monitor: Any?

    static let firstDelay: Duration = .milliseconds(450)
    /// Сколько после ухода с кнопки следующая подсказка ещё показывается без паузы.
    static let warmWindow: TimeInterval = 0.8

    func enter(_ owner: UUID, _ hint: Hint, rect: CGRect) {
        installMonitor()
        pending?.cancel()
        let next = Shown(owner: owner, hint: hint, rect: rect)
        if shown != nil || Date().timeIntervalSince(lastHidden) < Self.warmWindow {
            shown = next
            return
        }
        pending = Task { [weak self] in
            try? await Task.sleep(for: Self.firstDelay)
            guard !Task.isCancelled else { return }
            self?.shown = next
        }
    }

    func leave(_ owner: UUID) {
        if shown?.owner == owner {
            shown = nil
            lastHidden = Date()
        }
        pending?.cancel()
    }

    /// Для снимков самопроверки: показать подсказку сразу, без наведения.
    func preview(_ hint: Hint?, rect: CGRect) {
        shown = hint.map { Shown(owner: UUID(), hint: $0, rect: rect) }
    }

    /// Нажатие или клавиша прячут подсказку: человек уже действует, она мешает.
    func dismiss() {
        pending?.cancel()
        if shown != nil {
            shown = nil
            lastHidden = .distantPast
        }
    }

    private func installMonitor() {
        guard monitor == nil else { return }
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown, .keyDown, .scrollWheel]) { event in
            MainActor.assumeIsolated { HintCenter.shared.dismiss() }
            return event
        }
    }
}

enum HintSpace {
    static let name = "visor.hints"
}

private struct HintModifier: ViewModifier {
    let hint: Hint
    @State private var owner = UUID()
    @State private var frame: CGRect = .zero

    func body(content: Content) -> some View {
        content
            .onGeometryChange(for: CGRect.self) { $0.frame(in: .named(HintSpace.name)) } action: { frame = $0 }
            .onHover { inside in
                if inside { HintCenter.shared.enter(owner, hint, rect: frame) } else { HintCenter.shared.leave(owner) }
            }
            .onDisappear { HintCenter.shared.leave(owner) }
    }
}

extension View {
    /// Подсказка острова: название, пояснение и клавиши. Клавиши пишутся как на клавиатуре: «Пробел», «⌘→», «1».
    func hint(_ title: String, _ detail: String? = nil, keys: [String] = []) -> some View {
        modifier(HintModifier(hint: Hint(title: title, detail: detail, keys: keys)))
            .accessibilityHint(detail ?? "")
    }
}

/// Слой с облачком. Кладётся поверх острова, в той же системе координат, что и кнопки.
struct HintLayer: View {
    var center: HintCenter = .shared
    @State private var size: CGSize = .zero

    var body: some View {
        GeometryReader { proxy in
            if let shown = center.shown {
                HintBubble(hint: shown.hint)
                    .onGeometryChange(for: CGSize.self) { $0.size } action: { size = $0 }
                    .offset(position(for: shown.rect, in: proxy.size))
                    .opacity(size == .zero ? 0 : 1)
                    .transition(.opacity)
                    .id(shown.owner)
            }
        }
        .allowsHitTesting(false)
        .animation(.easeOut(duration: 0.12), value: center.shown == nil)
    }

    /// Под кнопкой, по центру; у края острова прижимается внутрь, внизу уходит над кнопкой.
    private func position(for rect: CGRect, in box: CGSize) -> CGSize {
        let margin: CGFloat = 8
        let x = min(max(margin, rect.midX - size.width / 2), max(margin, box.width - size.width - margin))
        var y = rect.maxY + 6
        if y + size.height > box.height - margin { y = rect.minY - 6 - size.height }
        return CGSize(width: x, height: max(margin, y))
    }
}

struct HintBubble: View {
    let hint: Hint

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 8) {
                Text(hint.title).font(.system(size: 12, weight: .semibold)).foregroundStyle(Palette.text)
                if !hint.keys.isEmpty {
                    Spacer(minLength: 0)
                    HStack(spacing: 3) {
                        ForEach(Array(hint.keys.enumerated()), id: \.offset) { index, key in
                            if index > 0 { Text("или").font(.system(size: 10)).foregroundStyle(Palette.muted) }
                            KeyCap(text: key)
                        }
                    }
                }
            }
            if let detail = hint.detail {
                Text(detail)
                    .font(.system(size: 11))
                    .foregroundStyle(Palette.muted)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 8)
        .frame(width: hint.detail == nil ? nil : 240, alignment: .leading)
        .fixedSize(horizontal: hint.detail == nil, vertical: true)
        .background(RoundedRectangle(cornerRadius: 10).fill(Color(white: 0.14)))
        .overlay(RoundedRectangle(cornerRadius: 10).stroke(Palette.cardBorder))
    }
}

struct KeyCap: View {
    let text: String

    var body: some View {
        Text(text)
            .font(.system(size: 10.5, weight: .medium, design: .rounded))
            .foregroundStyle(Palette.text)
            .padding(.horizontal, 5)
            .frame(minWidth: 18, minHeight: 18)
            .background(RoundedRectangle(cornerRadius: 5).fill(Color.white.opacity(0.12)))
            .overlay(RoundedRectangle(cornerRadius: 5).stroke(Color.white.opacity(0.18)))
    }
}
