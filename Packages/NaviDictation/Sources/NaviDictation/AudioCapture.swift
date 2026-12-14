@preconcurrency import AVFoundation
import AudioToolbox
import CoreAudio
import os

struct AudioChunk: @unchecked Sendable {
    let buffer: AVAudioPCMBuffer
}

enum DictationError: Error, LocalizedError {
    case noMicrophone
    case speechUnavailable

    var errorDescription: String? {
        switch self {
        case .noMicrophone: "No microphone input is available."
        case .speechUnavailable: "On-device speech recognition is not available for this language."
        }
    }
}

struct PreRollBuffer<Chunk> {
    let capacity: Int
    private(set) var chunks: [(chunk: Chunk, frames: Int)] = []
    private(set) var frames = 0

    init(capacity: Int) {
        self.capacity = capacity
    }

    mutating func append(_ chunk: Chunk, frames count: Int) {
        chunks.append((chunk, count))
        frames += count
        while let first = chunks.first, frames - first.frames >= capacity {
            frames -= first.frames
            chunks.removeFirst()
        }
    }

    mutating func drain() -> [Chunk] {
        defer {
            chunks = []
            frames = 0
        }
        return chunks.map(\.chunk)
    }
}

final class Microphone: @unchecked Sendable {
    typealias Sink = AsyncStream<AudioChunk>.Continuation

    static let preRoll: Double = 0.45
    static let quietToEnd: Duration = .milliseconds(200)
    static let quietToEndWhileTalking: Duration = .milliseconds(300)
    static let minimumTail: Duration = .milliseconds(40)
    static let maximumTail: Duration = .milliseconds(600)
    static let soundLevel: Float = 0.45

    private struct State: @unchecked Sendable {
        var running = false
        var unit: AudioUnit?
        var device: AudioObjectID?
        var keepsHeadphoneSound = true
        var format: AVAudioFormat?
        var router = CaptureRouter<AVAudioPCMBuffer, Sink>(preRollCapacity: 0)
        var level: Float = 0
        var bands: [Float] = Array(repeating: 0, count: SpectrumBands.count)
        var lastSound: ContinuousClock.Instant?
        var gate = SoundGate()
    }

    private let setup = NSRecursiveLock()
    private let spectrum = SpectrumAnalyzer()
    private let state = OSAllocatedUnfairLock(initialState: State())
    private static let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Microphone")
    private let listenerQueue = DispatchQueue(label: "com.donovanhiland.navi.microphone")
    private var defaultDeviceListener: AudioObjectPropertyListenerBlock?
    private let lostHandler = OSAllocatedUnfairLock<(@Sendable ([UUID]) -> Void)?>(initialState: nil)

    private static let defaultDeviceAddresses = [
        kAudioHardwarePropertyDefaultInputDevice, kAudioHardwarePropertyDefaultOutputDevice,
    ].map {
        AudioObjectPropertyAddress(
            mSelector: $0, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain
        )
    }

    init() {
        let listener: AudioObjectPropertyListenerBlock = { [weak self] _, _ in
            self?.restartIfInputChanged()
        }
        defaultDeviceListener = listener
        for var address in Self.defaultDeviceAddresses {
            AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &address, listenerQueue, listener)
        }
    }

    var keepsHeadphoneSound: Bool {
        get { state.withLock { $0.keepsHeadphoneSound } }
        set {
            state.withLock { $0.keepsHeadphoneSound = newValue }
            checkInput()
        }
    }

    func checkInput() {
        listenerQueue.async { [weak self] in self?.restartIfInputChanged() }
    }

    func onCaptureLost(_ handler: @escaping @Sendable ([UUID]) -> Void) {
        lostHandler.withLock { $0 = handler }
    }

    private func restartIfInputChanged() {
        setup.lock()
        defer { setup.unlock() }
        let (wasRunning, wasPrepared, capturing) = state.withLockUnchecked { ($0.running, $0.unit != nil, $0.router.ids) }
        guard wasPrepared, needsOtherDevice else { return }
        Self.logger.info("The input changed; setting up the microphone again")
        close(keepingCapture: true)
        do {
            if wasRunning { try open() } else { try prepare() }
            if wasRunning { return }
        } catch {
            Self.logger.error("Could not set up the new input: \(error.localizedDescription)")
        }
        let (ids, sinks) = state.withLockUnchecked { ($0.router.ids, $0.router.endAll()) }
        let lost = Array(Set(capturing + ids))
        if !lost.isEmpty { lostHandler.withLock { $0 }?(lost) }
        sinks.forEach { $0.finish() }
    }

    deinit {
        if let defaultDeviceListener {
            for var address in Self.defaultDeviceAddresses {
                AudioObjectRemovePropertyListenerBlock(
                    AudioObjectID(kAudioObjectSystemObject), &address, listenerQueue, defaultDeviceListener
                )
            }
        }
        close()
    }

    var isRunning: Bool { state.withLock { $0.running } }

    var level: Float { state.withLock { $0.level } }

    var bands: [Float] { state.withLockUnchecked { $0.bands } }

    private var needsOtherDevice: Bool {
        let (device, keepsHeadphoneSound) = state.withLockUnchecked { ($0.device, $0.keepsHeadphoneSound) }
        return InputDevice.current(keepsHeadphoneSound: keepsHeadphoneSound)?.id != device
    }

    func prepare() throws {
        setup.lock()
        defer { setup.unlock() }
        guard state.withLockUnchecked({ $0.unit == nil }) else { return }
        guard let device = InputDevice.current(keepsHeadphoneSound: keepsHeadphoneSound) else {
            throw DictationError.noMicrophone
        }
        let (unit, format) = try Self.makeInputUnit(
            device: device.id, context: Unmanaged.passUnretained(self).toOpaque()
        )
        state.withLockUnchecked {
            $0.unit = unit
            $0.device = device.id
            $0.format = format
            $0.router.preRoll = PreRollBuffer(capacity: Int(format.sampleRate * Self.preRoll))
        }
    }

    func open() throws {
        setup.lock()
        defer { setup.unlock() }
        guard !isRunning else { return }
        if needsOtherDevice { close(keepingCapture: true) }
        try prepare()
        guard let unit = state.withLockUnchecked({ state -> AudioUnit? in
            _ = state.router.preRoll.drain()
            return state.unit
        }) else { throw DictationError.noMicrophone }
        try Self.check(AudioOutputUnitStart(unit), "start the input")
        state.withLock { $0.running = true }
    }

    func pause() {
        pause(keepingCapture: false)
    }

    private func pause(keepingCapture: Bool) {
        setup.lock()
        defer { setup.unlock() }
        let (wasRunning, unit, sinks) = state.withLockUnchecked { state in
            let result = (state.running, state.unit, keepingCapture ? [] : state.router.endAll())
            state.running = false
            state.level = 0
            state.bands = Array(repeating: 0, count: SpectrumBands.count)
            _ = state.router.preRoll.drain()
            return result
        }
        sinks.forEach { $0.finish() }
        if wasRunning, let unit { AudioOutputUnitStop(unit) }
    }

    func close() {
        close(keepingCapture: false)
    }

    private func close(keepingCapture: Bool) {
        setup.lock()
        defer { setup.unlock() }
        pause(keepingCapture: keepingCapture)
        let unit = state.withLockUnchecked { state -> AudioUnit? in
            defer {
                state.unit = nil
                state.device = nil
                state.format = nil
            }
            return state.unit
        }
        guard let unit else { return }
        AudioUnitUninitialize(unit)
        AudioComponentInstanceDispose(unit)
    }

    func beginCapture(id: UUID, into sink: Sink, includePreRoll: Bool) {
        state.withLockUnchecked { state in
            if !state.router.isCapturing { state.gate = SoundGate() }
            for (sink, buffer) in state.router.begin(id: id, sink: sink, includePreRoll: includePreRoll) {
                sink.yield(AudioChunk(buffer: buffer))
            }
        }
    }

    func waitForReleaseTail(releasedAt released: ContinuousClock.Instant) async {
        while true {
            let now = ContinuousClock.now
            let lastSound = state.withLock { $0.lastSound }
            if Self.tailIsDone(sinceRelease: now - released, sinceSound: lastSound.map { now - $0 }) { return }
            try? await Task.sleep(for: .milliseconds(10))
        }
    }

    static func tailIsDone(sinceRelease: Duration, sinceSound: Duration?) -> Bool {
        if sinceRelease < minimumTail { return false }
        if sinceRelease >= maximumTail { return true }
        guard let sinceSound else { return true }
        let talkingAtRelease = sinceRelease - sinceSound > .zero - quietToEnd
        return sinceSound >= (talkingAtRelease ? quietToEndWhileTalking : quietToEnd)
    }

    func endCapture(id: UUID) {
        let sink = state.withLockUnchecked { $0.router.end(id: id) }
        sink?.finish()
    }

    private static func makeInputUnit(
        device: AudioObjectID, context: UnsafeMutableRawPointer
    ) throws -> (AudioUnit, AVAudioFormat) {
        var description = AudioComponentDescription(
            componentType: kAudioUnitType_Output, componentSubType: kAudioUnitSubType_HALOutput,
            componentManufacturer: kAudioUnitManufacturer_Apple, componentFlags: 0, componentFlagsMask: 0
        )
        guard let component = AudioComponentFindNext(nil, &description) else { throw DictationError.noMicrophone }
        var created: AudioUnit?
        try check(AudioComponentInstanceNew(component, &created), "create the input unit")
        guard let unit = created else { throw DictationError.noMicrophone }
        do {
            var on: UInt32 = 1
            var off: UInt32 = 0
            let flagSize = UInt32(MemoryLayout<UInt32>.size)
            try check(AudioUnitSetProperty(unit, kAudioOutputUnitProperty_EnableIO, kAudioUnitScope_Input, 1, &on, flagSize), "turn input on")
            try check(AudioUnitSetProperty(unit, kAudioOutputUnitProperty_EnableIO, kAudioUnitScope_Output, 0, &off, flagSize), "turn output off")

            var device = device
            try check(AudioUnitSetProperty(
                unit, kAudioOutputUnitProperty_CurrentDevice, kAudioUnitScope_Global, 0, &device,
                UInt32(MemoryLayout<AudioObjectID>.size)
            ), "pick the input device")

            var hardware = AudioStreamBasicDescription()
            var size = UInt32(MemoryLayout<AudioStreamBasicDescription>.size)
            try check(AudioUnitGetProperty(unit, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Input, 1, &hardware, &size), "read the input format")
            guard hardware.mSampleRate > 0, hardware.mChannelsPerFrame > 0,
                  let format = AVAudioFormat(standardFormatWithSampleRate: hardware.mSampleRate, channels: hardware.mChannelsPerFrame)
            else { throw DictationError.noMicrophone }
            var client = format.streamDescription.pointee
            try check(AudioUnitSetProperty(unit, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Output, 1, &client, size), "set the input format")

            var callback = AURenderCallbackStruct(inputProc: inputCallback, inputProcRefCon: context)
            try check(AudioUnitSetProperty(
                unit, kAudioOutputUnitProperty_SetInputCallback, kAudioUnitScope_Global, 0, &callback,
                UInt32(MemoryLayout<AURenderCallbackStruct>.size)
            ), "set the input callback")
            try check(AudioUnitInitialize(unit), "set up the input unit")
            return (unit, format)
        } catch {
            AudioComponentInstanceDispose(unit)
            throw error
        }
    }

    private static func check(_ status: OSStatus, _ step: String) throws {
        guard status != noErr else { return }
        logger.error("Could not \(step): OSStatus \(status)")
        throw DictationError.noMicrophone
    }

    private static let inputCallback: AURenderCallback = { context, flags, timeStamp, bus, frames, _ in
        let microphone = Unmanaged<Microphone>.fromOpaque(context).takeUnretainedValue()
        return microphone.render(flags: flags, timeStamp: timeStamp, bus: bus, frames: frames)
    }

    private func render(
        flags: UnsafeMutablePointer<AudioUnitRenderActionFlags>, timeStamp: UnsafePointer<AudioTimeStamp>,
        bus: UInt32, frames: UInt32
    ) -> OSStatus {
        guard let (unit, format) = state.withLockUnchecked({ state in state.unit.flatMap { unit in state.format.map { (unit, $0) } } }),
              let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames)
        else { return noErr }
        buffer.frameLength = frames
        let status = AudioUnitRender(unit, flags, timeStamp, bus, frames, buffer.mutableAudioBufferList)
        guard status == noErr else { return status }
        receive(buffer)
        return noErr
    }

    private func receive(_ buffer: AVAudioPCMBuffer) {
        let decibels = Self.decibels(of: buffer)
        let level = Self.loudness(decibels: decibels)
        let bands = Self.bands(of: buffer, using: spectrum)
        let now = ContinuousClock.now
        state.withLockUnchecked { state in
            state.level = level
            state.bands = bands
            if state.gate.isSound(decibels: decibels) { state.lastSound = now }
            for (sink, buffer) in state.router.receive(buffer, frames: Int(buffer.frameLength)) {
                sink.yield(AudioChunk(buffer: buffer))
            }
        }
    }

    private static func bands(of buffer: AVAudioPCMBuffer, using spectrum: SpectrumAnalyzer) -> [Float] {
        guard let channel = buffer.floatChannelData?[0], buffer.frameLength > 0 else {
            return Array(repeating: 0, count: SpectrumBands.count)
        }
        let samples = UnsafeBufferPointer(start: channel, count: Int(buffer.frameLength))
        return spectrum.bands(adding: samples, sampleRate: buffer.format.sampleRate)
    }

    static func loudness(of buffer: AVAudioPCMBuffer) -> Float {
        guard buffer.frameLength > 0 else { return 0 }
        return loudness(decibels: decibels(of: buffer))
    }

    static func loudness(decibels: Float) -> Float {
        max(0, min(1, (decibels + 50) / 50)).squareRoot()
    }

    static func decibels(of buffer: AVAudioPCMBuffer) -> Float {
        guard let channel = buffer.floatChannelData?[0], buffer.frameLength > 0 else { return -120 }
        var sum: Float = 0
        for index in 0 ..< Int(buffer.frameLength) {
            let sample = channel[index]
            sum += sample * sample
        }
        let rms = (sum / Float(buffer.frameLength)).squareRoot()
        return 20 * log10(max(rms, 0.000_001))
    }
}
