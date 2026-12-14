// Decode in display order and measure both cuts against normal consecutive frames.
import AVFoundation
import Foundation

func difference(_ a:[Int],_ b:[Int])->Double {
    var sum=0
    for i in a.indices {sum += abs(a[i]-b[i])}
    return Double(sum)/Double(a.count)
}
struct Clip {
    let first,last:[Int]
    let distances:[Double]
    init(_ path:String, seconds:Int) throws {
        let url=URL(fileURLWithPath:path)
        let asset=AVURLAsset(url:url,options:[AVURLAssetPreferPreciseDurationAndTimingKey:true])
        let video=asset.tracks(withMediaType:.video)[0]
        precondition(video.naturalSize==CGSize(width:1920,height:1080) && video.nominalFrameRate == 60)
        precondition(abs(video.timeRange.duration.seconds-Double(seconds))<0.0001)
        let audio=asset.tracks(withMediaType:.audio)
        precondition(audio.count == (seconds==14 ? 1 : 0))
        if let voice=audio.first {precondition(abs(voice.timeRange.duration.seconds-14)<0.01)}
        let reader=try AVAssetReader(asset:asset)
        let fmt=kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange
        let stream=AVAssetReaderTrackOutput(track:video,outputSettings:[kCVPixelBufferPixelFormatTypeKey as String:fmt])
        stream.alwaysCopiesSampleData=false
        reader.add(stream)
        guard reader.startReading() else {throw reader.error!}
        var n=0, start=[Int](), prev=[Int](), changes=[Double]()
        while let sample=stream.copyNextSampleBuffer(){
            autoreleasepool {
                let timestamp=sample.presentationTimeStamp.seconds
                precondition(abs(timestamp-Double(n)/60)<0.0001,"Cadence failure on frame \(n)")
                let buf=sample.imageBuffer!
                CVPixelBufferLockBaseAddress(buf,.readOnly)
                defer {CVPixelBufferUnlockBaseAddress(buf,.readOnly)}
                let strideY=CVPixelBufferGetBytesPerRowOfPlane(buf,0)
                let lum=CVPixelBufferGetBaseAddressOfPlane(buf,0)!.assumingMemoryBound(to:UInt8.self)
                var grid=[Int]()
                grid.reserveCapacity(14400)
                for row in stride(from:5,to:1080,by:12) {
                    for x in stride(from:5,to:1920,by:12) {grid.append(Int(lum[row*strideY+x]))}
                }
                if n==0 {start=grid} else {changes.append(difference(grid,prev))}
                prev=grid
                n+=1
            }
        }
        if let error=reader.error {throw error}
        precondition(n==seconds*60 && reader.status == .completed)
        precondition((changes.min() ?? 0)>0)
        first=start;last=prev;distances=changes
        print(path,"decoded", n, "frames, repeated frames",changes.filter{$0==0}.count)
    }
}
for dir in CommandLine.arguments.dropFirst() {
    let intro=try Clip(dir+"/intro.mp4",seconds:14)
    let loop=try Clip(dir+"/loop.mp4",seconds:8)
    let a=difference(intro.last,loop.first), b=difference(loop.last,loop.first)
    let typical=loop.distances.sorted()[loop.distances.count/2]
    let next=loop.distances.prefix(5).reduce(0,+)/5
    print("Mean luma difference / 255, intro to loop",a,"restart",b,"next five",next,"median",typical)
    precondition(max(a,b)<max(typical,next)*2.5)
}
