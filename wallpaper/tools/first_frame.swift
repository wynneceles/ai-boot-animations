// 提取视频第 0 秒首帧并保存为 PNG（优先使用系统解码器）
// 用法：swift tools/first_frame.swift <输入.mp4> <输出.png>
//
// Copyright (C) 2026 wynneceles
// 本程序以 GNU GPL v3 发布，见仓库根目录 LICENSE。
// This program is free software under the GNU General Public License v3.

import Foundation
import AVFoundation
import ImageIO
import UniformTypeIdentifiers

guard CommandLine.arguments.count == 3 else {
    fputs("用法: first_frame.swift <input.mp4> <output.png>\n", stderr)
    exit(2)
}

let inputURL = URL(fileURLWithPath: CommandLine.arguments[1])
let outputURL = URL(fileURLWithPath: CommandLine.arguments[2])

let asset = AVURLAsset(url: inputURL)
let generator = AVAssetImageGenerator(asset: asset)
generator.appliesPreferredTrackTransform = true
generator.requestedTimeToleranceBefore = .zero
generator.requestedTimeToleranceAfter = .zero

let image: CGImage
do {
    image = try await generator.image(at: .zero).image
} catch {
    fputs("系统解码失败，尝试 FFmpeg 软件解码：\(inputURL.lastPathComponent)\n", stderr)
    let decoder = Process()
    decoder.executableURL = URL(fileURLWithPath: "/usr/bin/env")
    decoder.arguments = ["ffmpeg", "-nostdin", "-v", "error", "-y", "-hwaccel", "none",
                         "-i", inputURL.path, "-frames:v", "1", "-update", "1", outputURL.path]
    do {
        try decoder.run()
        decoder.waitUntilExit()
        exit(decoder.terminationStatus)
    } catch {
        fputs("提取首帧失败：\(error)\n", stderr)
        exit(1)
    }
}

guard let dest = CGImageDestinationCreateWithURL(outputURL as CFURL, UTType.png.identifier as CFString, 1, nil) else {
    fputs("无法创建输出文件：\(outputURL.path)\n", stderr)
    exit(1)
}
CGImageDestinationAddImage(dest, image, nil)
guard CGImageDestinationFinalize(dest) else {
    fputs("写入 PNG 失败：\(outputURL.path)\n", stderr)
    exit(1)
}
