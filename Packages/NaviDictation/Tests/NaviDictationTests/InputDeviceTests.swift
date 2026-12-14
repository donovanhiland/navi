import CoreAudio
import Testing

@testable import NaviDictation

@Suite("Input device")
struct InputDeviceTests {
    private let headphoneMic = AudioDevice(id: 1, transport: kAudioDeviceTransportTypeBluetooth)
    private let headphones = AudioDevice(id: 2, transport: kAudioDeviceTransportTypeBluetooth)
    private let macMic = AudioDevice(id: 3, transport: kAudioDeviceTransportTypeBuiltIn)
    private let macSpeakers = AudioDevice(id: 4, transport: kAudioDeviceTransportTypeBuiltIn)
    private let usbMic = AudioDevice(id: 5, transport: kAudioDeviceTransportTypeUSB)

    private func pick(
        input: AudioDevice, output: AudioDevice?, inputs: [AudioDevice]? = nil,
        isLidClosed: Bool = false, keepsHeadphoneSound: Bool = true
    ) -> AudioDevice {
        InputDevice.pick(
            defaultInput: input, defaultOutput: output, inputs: inputs ?? [headphoneMic, usbMic, macMic],
            isLidClosed: isLidClosed, keepsHeadphoneSound: keepsHeadphoneSound
        )
    }

    @Test("Bluetooth headphones keep playing well: the Mac's microphone listens")
    func bluetoothHeadphones() {
        #expect(pick(input: headphoneMic, output: headphones) == macMic)
    }

    @Test("a microphone that is not Bluetooth is never replaced")
    func chosenMicrophone() {
        #expect(pick(input: usbMic, output: headphones) == usbMic)
    }

    @Test("a Bluetooth microphone stays when the sound plays somewhere else")
    func soundElsewhere() {
        #expect(pick(input: headphoneMic, output: macSpeakers) == headphoneMic)
        #expect(pick(input: headphoneMic, output: nil) == headphoneMic)
    }

    @Test("a closed lid or a Mac with no microphone uses the headphones")
    func noUsableMacMicrophone() {
        #expect(pick(input: headphoneMic, output: headphones, isLidClosed: true) == headphoneMic)
        #expect(pick(input: headphoneMic, output: headphones, inputs: [headphoneMic, usbMic]) == headphoneMic)
    }

    @Test("the setting turns it off")
    func settingOff() {
        #expect(pick(input: headphoneMic, output: headphones, keepsHeadphoneSound: false) == headphoneMic)
    }
}
