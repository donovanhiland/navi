import CoreAudio
import IOKit

struct AudioDevice: Equatable, Sendable {
    let id: AudioObjectID
    let transport: UInt32

    var isBluetooth: Bool {
        transport == kAudioDeviceTransportTypeBluetooth || transport == kAudioDeviceTransportTypeBluetoothLE
    }

    var isBuiltIn: Bool { transport == kAudioDeviceTransportTypeBuiltIn }
}

enum InputDevice {
    static func pick(
        defaultInput: AudioDevice, defaultOutput: AudioDevice?, inputs: [AudioDevice],
        isLidClosed: Bool, keepsHeadphoneSound: Bool
    ) -> AudioDevice {
        guard keepsHeadphoneSound, !isLidClosed, defaultInput.isBluetooth, defaultOutput?.isBluetooth == true
        else { return defaultInput }
        return inputs.first(where: \.isBuiltIn) ?? defaultInput
    }

    static func current(keepsHeadphoneSound: Bool) -> AudioDevice? {
        guard let input = device(kAudioHardwarePropertyDefaultInputDevice) else { return nil }
        guard keepsHeadphoneSound, input.isBluetooth else { return input }
        return pick(
            defaultInput: input, defaultOutput: device(kAudioHardwarePropertyDefaultOutputDevice),
            inputs: inputs(), isLidClosed: isLidClosed(), keepsHeadphoneSound: keepsHeadphoneSound
        )
    }

    private static func device(_ selector: AudioObjectPropertySelector) -> AudioDevice? {
        guard let id = number(of: AudioObjectID(kAudioObjectSystemObject), selector), id != kAudioObjectUnknown
        else { return nil }
        return AudioDevice(id: id, transport: number(of: id, kAudioDevicePropertyTransportType) ?? 0)
    }

    private static func inputs() -> [AudioDevice] {
        var address = address(kAudioHardwarePropertyDevices)
        let system = AudioObjectID(kAudioObjectSystemObject)
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(system, &address, 0, nil, &size) == noErr else { return [] }
        var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(system, &address, 0, nil, &size, &ids) == noErr else { return [] }
        return ids.prefix(Int(size) / MemoryLayout<AudioObjectID>.size)
            .filter(hasInput)
            .map { AudioDevice(id: $0, transport: number(of: $0, kAudioDevicePropertyTransportType) ?? 0) }
    }

    private static func hasInput(_ id: AudioObjectID) -> Bool {
        var address = address(kAudioDevicePropertyStreams, scope: kAudioObjectPropertyScopeInput)
        var size: UInt32 = 0
        return AudioObjectGetPropertyDataSize(id, &address, 0, nil, &size) == noErr && size > 0
    }

    private static func number(of id: AudioObjectID, _ selector: AudioObjectPropertySelector) -> UInt32? {
        var address = address(selector)
        var value: UInt32 = 0
        var size = UInt32(MemoryLayout<UInt32>.size)
        guard AudioObjectGetPropertyData(id, &address, 0, nil, &size, &value) == noErr else { return nil }
        return value
    }

    private static func address(
        _ selector: AudioObjectPropertySelector, scope: AudioObjectPropertyScope = kAudioObjectPropertyScopeGlobal
    ) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: selector, mScope: scope, mElement: kAudioObjectPropertyElementMain)
    }

    private static func isLidClosed() -> Bool {
        let service = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("IOPMrootDomain"))
        guard service != 0 else { return false }
        defer { IOObjectRelease(service) }
        let state = IORegistryEntryCreateCFProperty(service, "AppleClamshellState" as CFString, kCFAllocatorDefault, 0)
        return state?.takeRetainedValue() as? Bool ?? false
    }
}
