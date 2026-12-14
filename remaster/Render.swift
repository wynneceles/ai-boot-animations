// Offline renderer. Only finished video is shipped to the menu bar helpers.
import AVFoundation
import CoreGraphics
import ImageIO
import Metal
import MetalKit

let args = CommandLine.arguments
guard args.count >= 3, ["codex","antigravity"].contains(args[1]) else {
    fatalError("render codex|antigravity intro|loop|still [seconds…]")
}
let name = args[1], mode = args[2], codex = name == "codex"
let test = mode == "still", width = 1920, height = 1080, fps:Int32 = 60
let work = URL(fileURLWithPath:FileManager.default.currentDirectoryPath)
let out = work.appendingPathComponent("build/\(name)")
let files = codex ? ["observatory", "luna", "eclipse", "codex","oracle","eclipse-blink","oracle-blink"] : ["horizon", "dawn", "antigravity", "zenith","solstice","antigravity-blink","solstice-blink"]
try FileManager.default.createDirectory(at:out, withIntermediateDirectories:true)

guard let gpu = MTLCreateSystemDefaultDevice() else {fatalError("Metal GPU required for offline rendering")}
let queue = gpu.makeCommandQueue()!
let scene = try String(contentsOf:work.appendingPathComponent("Scene.metal"),encoding:.utf8)
let actors = try String(contentsOf:work.appendingPathComponent("Actors.metal"),encoding:.utf8)
let gemini = try String(contentsOf:work.appendingPathComponent("Gemini.metal"),encoding:.utf8)
let lib = try gpu.makeLibrary(source:scene.replacingOccurrences(of:"// ACTOR_SOURCE",with:actors + "\n" + gemini),options:nil)
let pipeline = try gpu.makeComputePipelineState(function:lib.makeFunction(name:"render")!)
let loader = MTKTextureLoader(device:gpu)
let textures = try files.map { key -> MTLTexture in
    let tex = try loader.newTexture(URL:work.appendingPathComponent("Art/\(key).png"),
       options:[.SRGB:false,.generateMipmaps:true,.origin:MTKTextureLoader.Origin.topLeft])
    print(key,tex.width,tex.height,tex.pixelFormat.rawValue)
    return tex
}
let upperArm = try codex ? textures[3] : loader.newTexture(URL:work.appendingPathComponent("Art/raised.png"),
    options:[.SRGB:false,.origin:MTKTextureLoader.Origin.topLeft])
let additional = try codex ? Array(textures.prefix(4)) : ["wake","voice","unbound","turn"].map { key in
    try loader.newTexture(URL:work.appendingPathComponent("Art/\(key).png"),
       options:[.SRGB:false,.origin:MTKTextureLoader.Origin.topLeft])
}
var cache:CVMetalTextureCache!
CVMetalTextureCacheCreate(nil,nil,gpu,nil,&cache)
let attrs:[String:Any] = [
    kCVPixelBufferMetalCompatibilityKey as String:true, kCVPixelBufferIOSurfacePropertiesKey as String: [:] as [String:Any],
    kCVPixelBufferPixelFormatTypeKey as String:kCVPixelFormatType_32BGRA,
    kCVPixelBufferWidthKey as String:width,kCVPixelBufferHeightKey as String:height
]
func draw(_ time:Float,_ pixel:CVPixelBuffer) {
    var wrap:CVMetalTexture?
    CVMetalTextureCacheCreateTextureFromImage(nil,cache,pixel,nil,.bgra8Unorm,width,height,0,&wrap)
    let buf = queue.makeCommandBuffer()!, enc = buf.makeComputeCommandEncoder()!
    enc.setComputePipelineState(pipeline)
    var params = SIMD4<Float>(time,codex ? 0 : 1,Float(width),Float(height))
    enc.setBytes(&params,length:MemoryLayout.size(ofValue:params),index:0)
    for i in textures.indices {enc.setTexture(textures[i],index:i)}
    enc.setTexture(upperArm,index:7)
    enc.setTexture(CVMetalTextureGetTexture(wrap!),index:8)
    for i in additional.indices {enc.setTexture(additional[i],index:i+9)}
    enc.dispatchThreads(MTLSize(width:width,height:height,depth:1),threadsPerThreadgroup:MTLSize(width:16,height:16,depth:1))
    enc.endEncoding()
    buf.commit()
    withExtendedLifetime(wrap){buf.waitUntilCompleted()}
    if let error = buf.error {fatalError(error.localizedDescription)}
}
func still(_ time:Float){
    var p:CVPixelBuffer?
    CVPixelBufferCreate(nil,width,height,kCVPixelFormatType_32BGRA,attrs as CFDictionary,&p)
    let b = p!
    draw(time,b)
    CVPixelBufferLockBaseAddress(b,.readOnly)
    defer { CVPixelBufferUnlockBaseAddress(b,.readOnly) }
    let c = CGContext(data:CVPixelBufferGetBaseAddress(b), width:width,height:height,bitsPerComponent:8,
        bytesPerRow:CVPixelBufferGetBytesPerRow(b),space:CGColorSpace(name:CGColorSpace.sRGB)!,
        bitmapInfo:CGBitmapInfo.byteOrder32Little.rawValue | CGImageAlphaInfo.premultipliedFirst.rawValue)!
    let path = out.appendingPathComponent(String(format:"%05.2f.png",time))
    let dest = CGImageDestinationCreateWithURL(path as CFURL,"public.png" as CFString,1,nil)!
    CGImageDestinationAddImage(dest,c.makeImage()!,nil)
    precondition(CGImageDestinationFinalize(dest))
}

// Reuse only the original local voice and effects. Pass through AAC without recompression.
func withAudio(_ picture:URL,_ movie:URL,_ duration:CMTime) throws {
    let comp = AVMutableComposition()
    for (kind,path) in [(AVMediaType.video,picture),(.audio,work.appendingPathComponent("../\(name)/assets/intro.mp4"))] {
        let asset = AVURLAsset(url:path,options:[AVURLAssetPreferPreciseDurationAndTimingKey:true])
        let src = asset.tracks(withMediaType:kind)[0]
        try comp.addMutableTrack(withMediaType:kind,preferredTrackID:kCMPersistentTrackID_Invalid)!
            .insertTimeRange(CMTimeRange(start:src.timeRange.start,duration:duration),of:src,at:.zero)
    }
    let exp = AVAssetExportSession(asset:comp,presetName:AVAssetExportPresetPassthrough)!
    exp.outputURL = movie
    exp.outputFileType = .mp4
    exp.shouldOptimizeForNetworkUse = true
    let done = DispatchSemaphore(value:0)
    exp.exportAsynchronously {done.signal()}
    done.wait()
    guard exp.status == .completed else { fatalError("Audio export failed \(String(describing:exp.error))") }
}
func movie(_ intro:Bool) throws {
    let count = Int(fps) * (intro ? 14 : 8), start = intro ? 0 : 14 * Int(fps)
    let target = out.appendingPathComponent(intro ? "intro.mp4" : "loop.mp4")
    let file = out.appendingPathComponent("frames-\(UUID()).mp4")
    let writer = try AVAssetWriter(outputURL:file,fileType:.mp4)
    writer.shouldOptimizeForNetworkUse = true
    let input = AVAssetWriterInput(mediaType:.video,outputSettings:[
        AVVideoCodecKey:AVVideoCodecType.hevc,AVVideoWidthKey:width, AVVideoHeightKey:height,
        AVVideoColorPropertiesKey:[AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
                                  AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
                                  AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2],
        AVVideoCompressionPropertiesKey:[AVVideoAverageBitRateKey:intro ? 20_000_000 : 13_000_000,
            AVVideoExpectedSourceFrameRateKey:60,AVVideoMaxKeyFrameIntervalKey:120,AVVideoAllowFrameReorderingKey:false]
    ])
    let sink = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput:input,sourcePixelBufferAttributes:attrs)
    writer.add(input)
    guard writer.startWriting() else {throw writer.error!}
    writer.startSession(atSourceTime:.zero)
    let stamp = Date()
    for i in 0..<count {
        try autoreleasepool {
            while !input.isReadyForMoreMediaData {
                if let error = writer.error {throw error}
                usleep(2000)
            }
            var p:CVPixelBuffer?
            guard CVPixelBufferPoolCreatePixelBuffer(nil,sink.pixelBufferPool!,&p)==0 else {fatalError("Buffer allocation failed")}
            draw(Float(i+start)/Float(fps),p!)
            guard sink.append(p!,withPresentationTime:CMTime(value:Int64(i),timescale:fps)) else {
                fatalError("Frame \(i): \(String(describing:writer.error))")
            }
            if i%120==0 {print(name,mode,i,count,Int(-stamp.timeIntervalSinceNow),"seconds");fflush(stdout)}
        }
    }
    let duration = CMTime(value:Int64(count),timescale:fps)
    writer.endSession(atSourceTime:duration)
    input.markAsFinished()
    let done = DispatchSemaphore(value:0)
    writer.finishWriting{done.signal()}
    done.wait()
    guard writer.status == .completed else {throw writer.error!}
    let mux = out.appendingPathComponent("mux-\(UUID()).mp4")
    if intro {try withAudio(file,mux,duration)}
    let src = intro ? mux : file
    guard rename(src.path,target.path)==0 else {fatalError("Cannot move output")}
    if intro {try FileManager.default.removeItem(at:file)}
    print("Finished",target.path,Int(-stamp.timeIntervalSinceNow),"seconds")
}
if test {for t in args.dropFirst(3) {autoreleasepool{still(Float(t)!)}}}
else if mode=="intro" || mode=="loop" {try movie(mode=="intro")}
else {fatalError("Use still, intro or loop")}
