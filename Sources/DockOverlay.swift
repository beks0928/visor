import AppKit
import SwiftUI

/// Что светится на экране, пока остров тащат: ближайший край и место, куда остров встанет, если его отпустить.
/// Координаты как в SwiftUI: начало в левом верхнем углу экрана.
@MainActor @Observable
final class DockHighlight {
    var visible = false
    /// Остров вернётся на вырез: светится его место на вырезе, край не светится.
    var home = false
    var edge: DockEdge = .bottom
    /// Яркость 0…1: растёт, когда остров подходит к краю.
    var strength: Double = 0
    /// Место, куда встанет остров.
    var slot: CGRect = .zero
    /// Видимая область экрана (без строки меню и Dock): вдоль её края идёт свет.
    var area: CGRect = .zero

    func show(_ target: EdgeDock.Target, area: CGRect, screen: CGRect) {
        home = target.home
        edge = target.edge
        strength = target.strength
        slot = Self.local(target.slot, in: screen)
        self.area = Self.local(area, in: screen)
        visible = true
    }

    /// Рамка из координат AppKit (начало внизу слева, общее для всех экранов) в координаты окна подсветки на этом экране.
    nonisolated static func local(_ rect: CGRect, in screen: CGRect) -> CGRect {
        CGRect(x: rect.minX - screen.minX, y: screen.maxY - rect.maxY, width: rect.width, height: rect.height)
    }
}

/// Подсветка поверх экрана. Свет виден и на тёмном, и на светлом фоне: под белой полосой лежит лёгкое затемнение.
struct DockOverlayView: View {
    let state: DockHighlight

    var body: some View {
        ZStack(alignment: .topLeading) {
            Color.clear
            if state.visible {
                if !state.home {
                    EdgeGlow(edge: state.edge, strength: state.strength)
                        .frame(width: state.area.width, height: state.area.height)
                        .offset(x: state.area.minX, y: state.area.minY)
                        .id(state.edge)
                        .transition(.opacity)
                }
                DockSlot(home: state.home, vertical: !state.home && state.edge.vertical)
                    .frame(width: state.slot.width, height: state.slot.height)
                    .offset(x: state.slot.minX, y: state.slot.minY)
                    .opacity(0.45 + 0.55 * state.strength)
                    .transition(.opacity)
            }
        }
        .animation(.easeOut(duration: 0.16), value: state.edge)
        .animation(.easeOut(duration: 0.16), value: state.home)
        .animation(.easeOut(duration: 0.16), value: state.visible)
        .allowsHitTesting(false)
    }
}

/// Свет вдоль края: яркая линия у самого края и свечение, которое гаснет внутрь экрана.
struct EdgeGlow: View {
    let edge: DockEdge
    let strength: Double

    var body: some View {
        let alignment: Alignment = switch edge {
        case .top: .top
        case .bottom: .bottom
        case .left: .leading
        case .right: .trailing
        }
        ZStack(alignment: alignment) {
            Color.clear
            band(depth: 96, color: .black, opacity: 0.26)
            band(depth: 52, color: .white, opacity: 0.38)
            band(depth: 2, color: .white, opacity: 0.95, solid: true)
        }
        .opacity(strength)
    }

    @ViewBuilder private func band(depth: CGFloat, color: Color, opacity: Double, solid: Bool = false) -> some View {
        let from: UnitPoint = switch edge {
        case .top: .top
        case .bottom: .bottom
        case .left: .leading
        case .right: .trailing
        }
        let to: UnitPoint = switch edge {
        case .top: .bottom
        case .bottom: .top
        case .left: .trailing
        case .right: .leading
        }
        LinearGradient(colors: [color.opacity(opacity), color.opacity(solid ? opacity : 0)], startPoint: from, endPoint: to)
            .frame(width: edge.vertical ? depth : nil, height: edge.vertical ? nil : depth)
    }
}

/// Место, куда встанет остров: его очертание. На вырезе повторяет остров у выреза (низ скруглён).
struct DockSlot: View {
    let home: Bool
    let vertical: Bool

    var body: some View {
        GeometryReader { proxy in
            let radius = home ? 12 : min(proxy.size.width, proxy.size.height) / 2
            let shape = UnevenRoundedRectangle(topLeadingRadius: home ? 0 : radius, bottomLeadingRadius: radius,
                                               bottomTrailingRadius: radius, topTrailingRadius: home ? 0 : radius, style: .continuous)
            ZStack {
                shape.fill(Color.black.opacity(0.42))
                shape.strokeBorder(Color.white.opacity(0.9), lineWidth: 1.5)
            }
        }
    }
}

/// Окно подсветки: прозрачное, на весь экран, мышь сквозь него проходит.
@MainActor
final class DockOverlay {
    let state = DockHighlight()
    private var panel: NSPanel?
    private var hiding: DispatchWorkItem?

    func show(_ target: EdgeDock.Target, area: CGRect, screen: NSScreen) {
        hiding?.cancel()
        hiding = nil
        let panel = panel ?? make()
        self.panel = panel
        if panel.frame != screen.frame { panel.setFrame(screen.frame, display: true) }
        state.show(target, area: area, screen: screen.frame)
        if !panel.isVisible { panel.orderFrontRegardless() }
    }

    /// Свет гаснет, потом окно убирается.
    func hide() {
        guard state.visible else { return }
        state.visible = false
        let work = DispatchWorkItem { [weak self] in self?.panel?.orderOut(nil) }
        hiding = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25, execute: work)
    }

    private func make() -> NSPanel {
        let panel = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.hidesOnDeactivate = false
        // Под самим островом (он на уровне строки состояния), но над окнами и Dock.
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.statusBar.rawValue - 1)
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        let host = NSHostingView(rootView: DockOverlayView(state: state))
        host.sizingOptions = []
        host.autoresizingMask = [.width, .height]
        panel.contentView = host
        return panel
    }
}
