import CoreAudio
import Foundation

/// Модуль «Наушники» (по умолчанию выключен): когда подключаются Bluetooth-наушники, например AirPods,
/// остров на несколько секунд показывает их имя и заряд.
/// Подключение замечается по списку звуковых устройств macOS (CoreAudio): разрешений для этого не нужно.
/// Заряд берётся оттуда же, откуда его берёт предупреждение о севших наушниках (`system_profiler`).
@MainActor
final class HeadphonesWatch {
    static let shared = HeadphonesWatch()

    private var known: Set<String> = []
    private var listener: AudioObjectPropertyListenerBlock?
    private static var devicesAddress = AudioObjectPropertyAddress(
        mSelector: kAudioHardwarePropertyDevices, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)

    // MARK: Правила (проверяются в самопроверке)

    /// Наушники, которых не было в прошлый раз: о них и сообщаем.
    nonisolated static func appeared(previous: Set<String>, current: Set<String>) -> [String] {
        current.subtracting(previous).sorted()
    }

    /// «AirPods Pro · 85%». Заряд считается по самому севшему наушнику, кейс не в счёт. Без данных о заряде только имя.
    nonisolated static func text(name: String, device: BluetoothDevice?) -> String {
        guard let device, let level = AlertPolicy.deviceLevel(device) else { return name }
        return "\(name) · \(level.percent)%"
    }

    /// Устройство из отчёта Bluetooth с этим именем. Имена в CoreAudio и в отчёте совпадают, регистр и пробелы по краям не важны.
    nonisolated static func match(_ name: String, in devices: [BluetoothDevice]) -> BluetoothDevice? {
        func fold(_ text: String) -> String { text.trimmingCharacters(in: .whitespaces).lowercased() }
        return devices.first { $0.connected && fold($0.name) == fold(name) }
    }

    // MARK: Звуковые устройства

    /// Имена Bluetooth-устройств, через которые сейчас можно выводить звук.
    nonisolated static func bluetoothOutputs() -> [String] {
        var address = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDevices, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        var size: UInt32 = 0
        let system = AudioObjectID(kAudioObjectSystemObject)
        guard AudioObjectGetPropertyDataSize(system, &address, 0, nil, &size) == noErr, size > 0 else { return [] }
        var ids = [AudioDeviceID](repeating: 0, count: Int(size) / MemoryLayout<AudioDeviceID>.size)
        guard AudioObjectGetPropertyData(system, &address, 0, nil, &size, &ids) == noErr else { return [] }
        return ids.compactMap { id in
            var transport: UInt32 = 0
            var transportSize = UInt32(MemoryLayout<UInt32>.size)
            var transportAddress = AudioObjectPropertyAddress(
                mSelector: kAudioDevicePropertyTransportType, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
            guard AudioObjectGetPropertyData(id, &transportAddress, 0, nil, &transportSize, &transport) == noErr,
                  transport == kAudioDeviceTransportTypeBluetooth || transport == kAudioDeviceTransportTypeBluetoothLE else { return nil }
            var streamsAddress = AudioObjectPropertyAddress(
                mSelector: kAudioDevicePropertyStreams, mScope: kAudioObjectPropertyScopeOutput, mElement: kAudioObjectPropertyElementMain)
            var streamsSize: UInt32 = 0
            guard AudioObjectGetPropertyDataSize(id, &streamsAddress, 0, nil, &streamsSize) == noErr, streamsSize > 0 else { return nil }
            var nameAddress = AudioObjectPropertyAddress(
                mSelector: kAudioObjectPropertyName, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
            var name: Unmanaged<CFString>?
            var nameSize = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
            let status = withUnsafeMutablePointer(to: &name) { AudioObjectGetPropertyData(id, &nameAddress, 0, nil, &nameSize, $0) }
            guard status == noErr, let value = name?.takeRetainedValue() else { return nil }
            return value as String
        }
    }

    // MARK: Слежение

    /// Включает и выключает слежение вместе с модулем.
    func sync(enabled: Bool) {
        guard !CommandLine.arguments.contains("--snapshot") else { return }
        let system = AudioObjectID(kAudioObjectSystemObject)
        if enabled, listener == nil {
            // Уже подключённые наушники новостью не считаются.
            known = Set(Self.bluetoothOutputs())
            let block: AudioObjectPropertyListenerBlock = { _, _ in
                Task { @MainActor in HeadphonesWatch.shared.devicesChanged() }
            }
            if AudioObjectAddPropertyListenerBlock(system, &Self.devicesAddress, .main, block) == noErr { listener = block }
        } else if !enabled, let block = listener {
            AudioObjectRemovePropertyListenerBlock(system, &Self.devicesAddress, .main, block)
            listener = nil
            known = []
        }
    }

    private func devicesChanged() {
        let current = Set(Self.bluetoothOutputs())
        let fresh = Self.appeared(previous: known, current: current)
        known = current
        for name in fresh { Task { await announce(name) } }
    }

    /// Заряд появляется в отчёте не сразу после подключения: до четырёх попыток с паузой в две секунды.
    private func announce(_ name: String) async {
        var device: BluetoothDevice?
        for attempt in 0..<4 {
            if attempt > 0 { try? await Task.sleep(for: .seconds(2)) }
            await SystemMonitor.shared.refreshBluetooth()
            device = Self.match(name, in: SystemMonitor.shared.bluetooth)
            if device.map({ !$0.batteries.isEmpty }) == true { break }
        }
        guard known.contains(name) else { return } // успели отключить
        AlertCenter.shared.flash(CapsuleAlert(kind: .deviceConnected, text: Self.text(name: name, device: device), symbol: "headphones",
                                              state: .done, blink: false), seconds: 6)
    }
}
