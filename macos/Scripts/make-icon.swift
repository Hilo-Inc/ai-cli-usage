// Draws the app icon (dark tile with three quota bars) into an .iconset directory.
// Usage: swift make-icon.swift <output.iconset>
import AppKit

guard CommandLine.arguments.count == 2 else {
    FileHandle.standardError.write(Data("usage: make-icon.swift <output.iconset>\n".utf8))
    exit(2)
}
let output = URL(fileURLWithPath: CommandLine.arguments[1])
try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)

func color(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat, _ a: CGFloat = 1) -> NSColor {
    NSColor(srgbRed: r / 255, green: g / 255, blue: b / 255, alpha: a)
}

func render(pixels: Int) -> Data {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels,
                               bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                               colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)

    // Work in a 32pt design grid scaled to the target size.
    let scale = CGFloat(pixels) / 32
    let transform = NSAffineTransform()
    transform.scale(by: scale)
    transform.concat()

    let tile = NSBezierPath(roundedRect: NSRect(x: 2, y: 2, width: 28, height: 28), xRadius: 7, yRadius: 7)
    NSGradient(starting: color(34, 39, 52), ending: color(17, 19, 26))!.draw(in: tile, angle: -90)
    color(120, 136, 170, 0.55).setStroke()
    tile.lineWidth = 0.6
    tile.stroke()

    let bars: [(y: CGFloat, fraction: CGFloat, fill: NSColor)] = [
        (19.5, 0.80, color(224, 130, 86)), (14, 0.94, color(16, 185, 129)), (8.5, 0.96, color(91, 155, 255)),
    ]
    for bar in bars {
        let track = NSRect(x: 7, y: bar.y, width: 18, height: 4)
        color(255, 255, 255, 0.2).setFill()
        NSBezierPath(roundedRect: track, xRadius: 2, yRadius: 2).fill()
        bar.fill.setFill()
        NSBezierPath(roundedRect: NSRect(x: track.minX, y: track.minY, width: track.width * bar.fraction, height: 4),
                     xRadius: 2, yRadius: 2).fill()
    }

    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

for points in [16, 32, 128, 256, 512] {
    try render(pixels: points).write(to: output.appendingPathComponent("icon_\(points)x\(points).png"))
    try render(pixels: points * 2).write(to: output.appendingPathComponent("icon_\(points)x\(points)@2x.png"))
}
