import AVFoundation
import AppKit
// usage: frames <video> <outdir> <start> <end> <step> <cols> <rows> <cellWidth>
let a = CommandLine.arguments
let asset = AVURLAsset(url: URL(fileURLWithPath: a[1]))
let out = a[2]; let start = Double(a[3])!; let end = Double(a[4])!; let step = Double(a[5])!
let cols = Int(a[6])!, rows = Int(a[7])!, cw = CGFloat(Double(a[8])!)
let ch = cw * 9 / 16, label: CGFloat = 22
let gen = AVAssetImageGenerator(asset: asset)
gen.appliesPreferredTrackTransform = true
gen.requestedTimeToleranceBefore = CMTime(seconds: 0.5, preferredTimescale: 600)
gen.requestedTimeToleranceAfter = CMTime(seconds: 0.5, preferredTimescale: 600)
var times: [Double] = []; var t = start; while t <= end { times.append(t); t += step }
let per = cols * rows; var sheet = 0
for chunk in stride(from: 0, to: times.count, by: per) {
  let slice = Array(times[chunk..<min(chunk+per, times.count)])
  let W = Int(CGFloat(cols) * cw), H = Int(CGFloat(rows) * (ch + label))
  let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: W, pixelsHigh: H, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
  NSGraphicsContext.saveGraphicsState(); NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
  NSColor.black.setFill(); NSRect(x: 0, y: 0, width: W, height: H).fill()
  for (i, tt) in slice.enumerated() {
    let c = i % cols, r = i / cols
    let x = CGFloat(c) * cw, yTop = CGFloat(H) - CGFloat(r) * (ch + label)
    if let img = try? gen.copyCGImage(at: CMTime(seconds: tt, preferredTimescale: 600), actualTime: nil) {
      NSImage(cgImage: img, size: .zero).draw(in: NSRect(x: x, y: yTop - label - ch, width: cw, height: ch))
    }
    let s = String(format: "%02d:%02d", Int(tt)/60, Int(tt)%60)
    (s as NSString).draw(at: NSPoint(x: x + 4, y: yTop - label + 3), withAttributes: [.foregroundColor: NSColor.yellow, .font: NSFont.boldSystemFont(ofSize: 16)])
  }
  NSGraphicsContext.restoreGraphicsState()
  let name = String(format: "%@/sheet_%03d_%04d.png", out, sheet, Int(slice[0]))
  try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: name))
  sheet += 1
}
print("sheets:", sheet)
