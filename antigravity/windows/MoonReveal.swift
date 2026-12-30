// Run from repository root on macOS after replacing intro_moon.mov.
// swift antigravity/windows/MoonReveal.swift | gzip -n -2 > antigravity/windows/src/MoonReveal.gz
// cp antigravity/windows/src/MoonReveal.gz windows-all-in-one/src/
import AVFoundation
let input = AVURLAsset(url: URL(fileURLWithPath: "antigravity/assets/intro_moon.mov"))
let track = input.tracks(withMediaType: .video).first!
let reader = try AVAssetReader(asset: input)
let source = AVAssetReaderTrackOutput(track: track, outputSettings: [
    kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA
])
reader.add(source)
precondition(reader.startReading())
var n = 0
while let sample = source.copyNextSampleBuffer() {
    defer { n += 1 }
    precondition(abs(CMSampleBufferGetPresentationTimeStamp(sample).seconds * 60 - Double(n)) < 0.01)
    guard n >= 361 else { continue }
    let frame = CMSampleBufferGetImageBuffer(sample)!
    CVPixelBufferLockBaseAddress(frame, .readOnly)
    defer { CVPixelBufferUnlockBaseAddress(frame, .readOnly) }
    precondition(CVPixelBufferGetWidth(frame) == 1920 && CVPixelBufferGetHeight(frame) == 1080)
    let stride = CVPixelBufferGetBytesPerRow(frame)
    let base = CVPixelBufferGetBaseAddress(frame)!.assumingMemoryBound(to: UInt8.self)
    var left = 1920
    for y in 0..<1080 {
        let row = base + y * stride
        for x in 0..<left where row[x * 4 + 3] != 0 { left = x; break }
    }
    if n == 390 { precondition(left == 1920); continue }
    precondition(left < 1920)
    // Crop only fully transparent columns. WPF Pbgra32 requires RGB <= alpha.
    var offset = Int32(left).littleEndian
    let width = 1920 - left
    var data = Data(bytes: &offset, count: 4)
    for y in 0..<1080 {
        data.append(base + y * stride + left * 4, count: width * 4)
    }
    data.withUnsafeMutableBytes { (bytes: UnsafeMutableRawBufferPointer) in
        let p = bytes.bindMemory(to: UInt8.self)
        for i in Swift.stride(from: 4, to: bytes.count, by: 4) {
            let a = p[i+3]
            p[i] = min(p[i], a)
            p[i+1] = min(p[i+1], a)
            p[i+2] = min(p[i+2], a)
        }
    }
    FileHandle.standardOutput.write(data)
}
precondition(n == 391 && reader.status == .completed)
