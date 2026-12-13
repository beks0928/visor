import CoreAudio
import Foundation

/// Музыку прерывает микрофон: диктовка, звонок, голосовое сообщение. Как только любая программа включает микрофон,
/// Visor сам плавно гасит музыку на этом Mac и ставит её на паузу, а когда микрофон выключается, включает обратно.
/// Программа диктовки, которая сама ставит музыку на паузу, делает это резко: у неё эту настройку стоит выключить.
@MainActor
final class MicWatch {
    static let shared = MicWatch()
    static let key = "media.fadeOnMic"

    /// Включено в «Настройки → Звук». По умолчанию включено.
    var enabled: Bool {
        get { UserDefaults.standard.object(forKey: Self.key) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: Self.key) }
    }

    private var device: AudioDeviceID = 0
    private var listener: AudioObjectPropertyListenerBlock?
    private var defaultListener: AudioObjectPropertyListenerBlock?
    /// Источник, который поставили на паузу из-за микрофона: его и включаем обратно.
    private var pausedSource: String?
    private var micOn = false

    // MARK: Правила (проверяются в самопроверке)

    enum Action: Equatable { case none, fadeOut, resume }

    /// Что сделать, когда микрофон включился или выключился. Гасим только музыку, которая играет на этом Mac.
    nonisolated static func action(micOn: Bool, playingHere: Bool, pausedByUs: Bool, enabled: Bool) -> Action {
        guard enabled else { return .none }
        if micOn { return playingHere ? .fadeOut : .none }
        return pausedByUs ? .resume : .none
    }

    // MARK: Слежение

    func start() {
        guard !CommandLine.arguments.contains("--snapshot"), defaultListener == nil else { return }
        var address = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultInputDevice,
                                                 mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        let block: AudioObjectPropertyListenerBlock = { _, _ in Task { @MainActor in MicWatch.shared.attach() } }
        if AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &address, .main, block) == noErr { defaultListener = block }
        attach()
    }

    /// Следим за микрофоном по умолчанию; сменили микрофон (подключили наушники) — следим за новым.
    private func attach() {
        var address = Self.runningAddress
        if let listener, device != 0 { AudioObjectRemovePropertyListenerBlock(device, &address, .main, listener) }
        listener = nil
        device = Self.defaultInput()
        guard device != 0 else { return }
        let block: AudioObjectPropertyListenerBlock = { _, _ in Task { @MainActor in MicWatch.shared.changed() } }
        if AudioObjectAddPropertyListenerBlock(device, &address, .main, block) == noErr { listener = block }
        micOn = Self.isRunning(device)
    }

    private func changed() {
        let on = Self.isRunning(device)
        guard on != micOn else { return }
        micOn = on
        let player = PlayerController.shared
        let track = player.nowPlaying
        let playingHere = track?.isPlaying == true && track?.device == nil && track?.controllable == true
        switch Self.action(micOn: on, playingHere: playingHere, pausedByUs: pausedSource != nil, enabled: enabled) {
        case .fadeOut:
            pausedSource = track?.source.id
            // Медленная плавная пауза, как при любом прерывании: громкость уходит в ноль, плеер встаёт, громкость возвращается.
            Task { await player.send(.playPause, slow: true) }
        case .resume:
            let source = pausedSource
            pausedSource = nil
            // Включаем, только если играет то же и оно всё ещё на паузе (вы не включили другое сами).
            if let current = player.nowPlaying, current.source.id == source, current.isPlaying == false {
                Task { await player.send(.playPause) }
            }
        case .none:
            if !on { pausedSource = nil }
        }
    }

    // MARK: CoreAudio

    private static var runningAddress = AudioObjectPropertyAddress(
        mSelector: kAudioDevicePropertyDeviceIsRunningSomewhere, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)

    private static func defaultInput() -> AudioDeviceID {
        var address = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultInputDevice,
                                                 mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        var id: AudioDeviceID = 0
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        return AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size, &id) == noErr ? id : 0
    }

    /// Микрофон сейчас пишет какая-то программа.
    private static func isRunning(_ device: AudioDeviceID) -> Bool {
        var address = runningAddress
        var running: UInt32 = 0
        var size = UInt32(MemoryLayout<UInt32>.size)
        return AudioObjectGetPropertyData(device, &address, 0, nil, &size, &running) == noErr && running != 0
    }
}
