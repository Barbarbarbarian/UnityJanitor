#:package SkiaSharp@3.116.1
// UnityJanitor 应用图标生成器（dotnet run MakeIcon.cs -- <输出目录> <预览目录>）
// 设计：深蓝紫渐变圆角底 + 白色等轴立方体（Unity 工程意象）
//       + 琥珀色扫帚（janitor 语义）+ 星芒（清洁后的闪亮）。
// 产物：app.ico（16/24/32/48/64/128/256，小尺寸 BMP 条目 + 256 PNG 条目，最大兼容）
//       icon_256.png（Avalonia 窗口图标用）
// 画布 1024 超采样后缩到各档，保证小尺寸边缘干净。

using SkiaSharp;

var outDir = args.Length > 0 ? args[0] : ".";
var previewDir = args.Length > 1 ? args[1] : outDir;
Directory.CreateDirectory(outDir);
Directory.CreateDirectory(previewDir);

const int S = 1024;

// —— 导出各尺寸 PNG：≥48 用完整设计，≤32 用极简设计（小尺寸必须是一个清晰剪影）——
int[] sizes = [16, 24, 32, 48, 64, 128, 256];
var pngs = new Dictionary<int, byte[]>();
foreach (var sz in sizes) {
    var info = new SKImageInfo(S, S, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var surface = SKSurface.Create(info);
    var c = surface.Canvas;
    if (sz >= 48) DrawFull(c);
    else DrawMinimal(c);
    using var master = surface.Snapshot();

    var si = new SKImageInfo(sz, sz, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var ss = SKSurface.Create(si);
    ss.Canvas.DrawImage(master, new SKRect(0, 0, sz, sz),
        new SKSamplingOptions(new SKCubicResampler(1f / 3f, 1f / 3f)));   // Mitchell
    using var img = ss.Snapshot();
    using var data = img.Encode(SKEncodedImageFormat.Png, 100);
    pngs[sz] = data.ToArray();
}

File.WriteAllBytes(Path.Combine(outDir, "app.ico"), BuildIco(pngs));
File.WriteAllBytes(Path.Combine(outDir, "icon_256.png"), pngs[256]);
foreach (var sz in new[] { 256, 48, 16 })
    File.WriteAllBytes(Path.Combine(previewDir, $"preview_{sz}.png"), pngs[sz]);
Console.WriteLine($"OK -> {Path.GetFullPath(outDir)}");

// ============ 绘制元素 ============

static void DrawBackground(SKCanvas c) {
    float r = S * 0.225f;
    var bgRect = new SKRect(0, 0, S, S);
    using (var bg = new SKPaint { IsAntialias = true }) {
        bg.Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0), new SKPoint(S, S),
            [new SKColor(0x1D, 0x28, 0x51), new SKColor(0x4A, 0x3A, 0x9C)],
            null, SKShaderTileMode.Clamp);
        // DrawRoundRect 的 6 浮点重载是 (x, y, w, h, rx, ry)，不是 (left, top, right, bottom)
        c.DrawRoundRect(0, 0, S, S, r, r, bg);
    }
    // 后续元素统一裁剪在圆角内
    c.ClipRoundRect(new SKRoundRect(bgRect, r), antialias: true);
    // 顶部光泽 + 底部压暗，增加体积感
    using (var gloss = new SKPaint { IsAntialias = true }) {
        gloss.Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0), new SKPoint(0, S * 0.55f),
            [new SKColor(0xFF, 0xFF, 0xFF, 0x24), new SKColor(0xFF, 0xFF, 0xFF, 0x00)],
            null, SKShaderTileMode.Clamp);
        c.DrawRoundRect(0, 0, S, S, r, r, gloss);
        gloss.Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, S), new SKPoint(0, S * 0.6f),
            [new SKColor(0x00, 0x00, 0x00, 0x33), new SKColor(0x00, 0x00, 0x00, 0x00)],
            null, SKShaderTileMode.Clamp);
        c.DrawRoundRect(0, 0, S, S, r, r, gloss);
    }
}

static void DrawFull(SKCanvas c) {
    DrawBackground(c);
    // —— 立方体：等轴测三面，光从右上来（右面亮、左面暗、顶面最亮）——
    DrawCube(c, new SKPoint(438, 452), 232);
    // —— 扫帚：斜 45° 放右下，扫毛朝左下立方体方向 ——
    DrawBroom(c, new SKPoint(712, 676));
    // —— 星芒：清洁后的闪亮（整体左移，避免贴右边）——
    Sparkle(c, new SKPoint(772, 288), 96);
    Sparkle(c, new SKPoint(846, 430), 40);
}

// ≤32px 专用：立方体放大、内棱加粗、三面明暗拉开，扫帚简化为两段粗色带——小尺寸要的是剪影可读
static void DrawMinimal(SKCanvas c) {
    DrawBackground(c);
    DrawCube(c, new SKPoint(370, 460), 400, strokeScale: 0.10f, innerScale: 1.9f,
        top: new SKColor(0xFF, 0xFF, 0xFF, 0xFF),
        right: new SKColor(0xFF, 0xFF, 0xFF, 0xE2),
        left: new SKColor(0xFF, 0xFF, 0xFF, 0x8E));
    using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke };
    // 扫毛：浅金宽斜带，从立方体右下角扫出（小尺寸下"扫过"的动势剪影）
    paint.StrokeWidth = 210;
    paint.Color = new SKColor(0xF2, 0xCD, 0x86);
    c.DrawLine(640, 690, 790, 840, paint);
    // 柄：琥珀窄斜带（右上）
    paint.StrokeWidth = 115;
    paint.Color = new SKColor(0xE8, 0xA8, 0x4E);
    c.DrawLine(850, 720, 950, 820, paint);
}

static void DrawCube(SKCanvas c, SKPoint ctr, float a,
    float strokeScale = 0.052f, float innerScale = 1f,
    SKColor? top = null, SKColor? right = null, SKColor? left = null) {
    float w = a * 0.866f, q = a * 0.5f;   // 等轴测：半宽 0.866a、顶面半高 0.5a
    var V = new SKPoint(ctr.X, ctr.Y - a / 2);          // 顶面菱形中心
    var N = V + new SKPoint(0, -q);
    var E = V + new SKPoint(w, 0);
    var So = V + new SKPoint(0, q);                      // 顶面下顶点（前上角）
    var W = V + new SKPoint(-w, 0);
    var Sd = So + new SKPoint(0, a);                     // 底棱中点
    var Wd = W + new SKPoint(0, a);
    var Ed = E + new SKPoint(0, a);

    using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
    DrawFace(c, fill, [N, E, So, W], top ?? new SKColor(0xFF, 0xFF, 0xFF, 0xFF));   // 顶面
    DrawFace(c, fill, [So, Ed, Sd, Wd], right ?? new SKColor(0xFF, 0xFF, 0xFF, 0xC8)); // 右面
    DrawFace(c, fill, [So, Sd, Wd, W], left ?? new SKColor(0xFF, 0xFF, 0xFF, 0x82));   // 左面

    using var line = new SKPaint {
        IsAntialias = true, Style = SKPaintStyle.Stroke,
        StrokeWidth = a * strokeScale, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round,
        Color = SKColors.White,
    };
    Stroke(c, line, [N, E, Ed, Sd, Wd, W], close: true);   // 外轮廓（必须闭合，否则左上棱漏画）
    // 内棱单独加粗：小尺寸时立体感全靠它
    line.StrokeWidth = a * strokeScale * innerScale;
    Stroke(c, line, [N, So]);                 // 顶面后棱
    Stroke(c, line, [So, Sd]);                // 前竖棱
}

static void DrawFace(SKCanvas c, SKPaint fill, SKPoint[] pts, SKColor color) {
    fill.Color = color;
    var p = new SKPath();
    p.MoveTo(pts[0]);
    for (int i = 1; i < pts.Length; i++) p.LineTo(pts[i]);
    p.Close();
    c.DrawPath(p, fill);
}

static void Stroke(SKCanvas c, SKPaint line, SKPoint[] pts, bool close = false) {
    var p = new SKPath();
    p.MoveTo(pts[0]);
    for (int i = 1; i < pts.Length; i++) p.LineTo(pts[i]);
    if (close) p.Close();
    c.DrawPath(p, line);
}

static void DrawBroom(SKCanvas c, SKPoint pos) {
    c.Save();
    c.Translate(pos.X, pos.Y);
    c.RotateDegrees(45);   // 柄指向右上，扫毛指向左下

    using var paint = new SKPaint { IsAntialias = true };
    // 柄（琥珀）+ 顶端小段深色握把（参数为 x, y, w, h）
    paint.Color = new SKColor(0xE8, 0xA8, 0x4E);
    c.DrawRoundRect(-14, -300, 28, 316, 14, 14, paint);
    paint.Color = new SKColor(0xC0, 0x83, 0x3C);
    c.DrawRoundRect(-14, -300, 28, 84, 14, 14, paint);
    // 金属箍
    paint.Color = new SKColor(0xC9, 0xD2, 0xDE);
    c.DrawRoundRect(-20, 6, 40, 36, 9, 9, paint);
    // 扫毛束：梯形（同色描边圆角化）
    paint.Color = new SKColor(0xF2, 0xCD, 0x86);
    var tuft = new SKPath();
    tuft.MoveTo(-16, 34);
    tuft.LineTo(16, 34);
    tuft.LineTo(54, 196);
    tuft.LineTo(-54, 196);
    tuft.Close();
    paint.Style = SKPaintStyle.Fill;
    c.DrawPath(tuft, paint);
    paint.Style = SKPaintStyle.Stroke;
    paint.StrokeWidth = 16;
    paint.StrokeJoin = SKStrokeJoin.Round;
    paint.StrokeCap = SKStrokeCap.Round;
    c.DrawPath(tuft, paint);
    // 毛束分隔线
    paint.StrokeWidth = 7;
    paint.Color = new SKColor(0xC8, 0x9A, 0x4E, 0xB4);
    foreach (var x in new[] { -27f, 1f, 29f }) {
        var seg = new SKPath();
        seg.MoveTo(x * 0.5f, 58);
        seg.LineTo(x, 192);
        c.DrawPath(seg, paint);
    }
    c.Restore();

    // 扫过的运动线（画布坐标，毛的左下方向）
    paint.Style = SKPaintStyle.Stroke;
    paint.StrokeWidth = 15;
    paint.StrokeCap = SKStrokeCap.Round;
    paint.Color = new SKColor(0xFF, 0xFF, 0xFF, 0x59);
    foreach (var (x, y, len) in new[] { (372f, 800f, 96f), (326f, 864f, 66f), (300f, 924f, 42f) }) {
        var seg = new SKPath();
        seg.MoveTo(x, y);
        seg.LineTo(x - len, y + len * 0.32f);
        c.DrawPath(seg, paint);
    }
}

static void Sparkle(SKCanvas c, SKPoint ctr, float R) {
    float k = R * 0.22f;
    var p = new SKPath();
    p.MoveTo(ctr.X, ctr.Y - R);
    p.QuadTo(ctr.X + k, ctr.Y - k, ctr.X + R, ctr.Y);
    p.QuadTo(ctr.X + k, ctr.Y + k, ctr.X, ctr.Y + R);
    p.QuadTo(ctr.X - k, ctr.Y + k, ctr.X - R, ctr.Y);
    p.QuadTo(ctr.X - k, ctr.Y - k, ctr.X, ctr.Y - R);
    p.Close();
    using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.Fill };
    c.DrawPath(p, paint);
}

// ============ ICO 容器 ============

// ≤128 档写 32bpp BMP DIB（自底向上 + AND mask），256 写 PNG 条目——兼容性最优组合。
static byte[] BuildIco(Dictionary<int, byte[]> pngs) {
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write((short)0);                    // reserved
    w.Write((short)1);                    // type: icon
    w.Write((short)pngs.Count);           // count
    var entries = pngs.OrderBy(kv => kv.Key).ToList();
    int offset = 6 + 16 * entries.Count;
    var blobs = new List<byte[]>();
    foreach (var (sz, _) in entries) {
        byte s = (byte)(sz >= 256 ? 0 : sz);
        byte[] blob = sz >= 256 ? pngs[sz] : BuildBmpEntry(pngs[sz], sz);
        w.Write(s); w.Write(s);           // width / height
        w.Write((byte)0);                 // palette
        w.Write((byte)0);                 // reserved
        w.Write((short)1);                // planes
        w.Write((short)32);               // bpp
        w.Write(blob.Length);
        w.Write(offset);
        offset += blob.Length;
        blobs.Add(blob);
    }
    foreach (var b in blobs) w.Write(b);
    w.Flush();
    return ms.ToArray();
}

static byte[] BuildBmpEntry(byte[] png, int sz) {
    using var bmp = SKBitmap.Decode(png);
    using var raw = new SKBitmap(new SKImageInfo(sz, sz, SKColorType.Bgra8888, SKAlphaType.Unpremul));
    bmp.PeekPixels()!.ReadPixels(raw.Info, raw.GetPixels(), raw.RowBytes, 0, 0);
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write(40);                          // BITMAPINFOHEADER
    w.Write(sz);                          // biWidth
    w.Write(sz * 2);                      // biHeight（XOR + AND）
    w.Write((short)1);                    // planes
    w.Write((short)32);                   // bpp
    w.Write(0); w.Write(0); w.Write(0);   // compression / size / resolution
    w.Write(0); w.Write(0);               // palette / important
    for (int y = sz - 1; y >= 0; y--) {   // 自底向上
        var row = new byte[sz * 4];
        System.Runtime.InteropServices.Marshal.Copy(raw.GetPixels() + y * raw.RowBytes, row, 0, sz * 4);
        w.Write(row);
    }
    int maskStride = (sz + 31) / 32 * 4;  // AND mask 全 0（alpha 通道已表达透明）
    w.Write(new byte[maskStride * sz]);
    w.Flush();
    return ms.ToArray();
}
