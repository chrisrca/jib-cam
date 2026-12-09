using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Jibbers.Sdk;
using PhoneCam;
using PhoneCam.Integration;
using PhoneCam.Server;

// `dotnet run -- keepawake <path>`: writes the phone page's keep-the-screen-on video.
if (args.Length == 2 && args[0] == "keepawake")
{
    ClipRecorder.EncodeForTest(args[1], 64, 64, 30);
    Console.WriteLine($"wrote {args[1]} ({new FileInfo(args[1]).Length} bytes)");
    return 0;
}

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
bool Near(Vector3 a, Vector3 b, float eps = 1e-3f) => CamMath.Length(a - b) < eps;

// ---- math ----
var rnd = new Random(1);
var allOk = true;
for (var i = 0; i < 2000; i++)
{
    var f = CamMath.Normalize(new((float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1), new(0, 0, 1));
    var u0 = new Vector3((float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1);
    var q = CamMath.LookRotation(f, u0);
    var up = CamMath.Rotate(q, new(0, 1, 0));
    var right = CamMath.Rotate(q, new(1, 0, 0));
    // forward is exact; up is in the plane of f and u0, on u0's side; right = up x forward (Unity's left-handed basis).
    allOk &= Near(CamMath.Rotate(q, new(0, 0, 1)), f) && Math.Abs(CamMath.Dot(up, f)) < 1e-3f && CamMath.Dot(up, u0) >= -1e-3f
        && Near(right, CamMath.Cross(up, f));
}
Check(allOk, "LookRotation: +Z is forward, +Y leans to up, a right-handed-in-Unity basis (2000 random)");
Check(Near(CamMath.Rotate(CamMath.Yaw(90), new(0, 0, 1)), new(1, 0, 0)), "Yaw(90) turns +Z to +X (to the right in Unity)");
Check(Math.Abs(CamMath.HeadingOf(CamMath.LookRotation(new(1, 0, 1), new(0, 1, 0))) - 45) < 0.01f, "HeadingOf a NE look is 45");
Check(Math.Abs(CamMath.HeadingOf(CamMath.LookRotation(new(0, -1, 0), new(1, 0, 0))) - 90) < 0.01f, "HeadingOf straight down uses the picture's top");
var a = CamMath.Yaw(10);
var b = CamMath.Yaw(110);
Check(Math.Abs(CamMath.HeadingOf(CamMath.Slerp(a, b, 0.5f)) - 60) < 0.01f, "Slerp halfway between 10 and 110 is 60");
// Recentering: offset = heading(camera) - heading(phone); then Yaw(offset) * phone faces the camera's heading.
var cam = CamMath.LookRotation(new(-1, 0.2f, 0.3f), new(0, 1, 0));
var phone = CamMath.LookRotation(new(0.4f, -0.3f, 1), new(0.1f, 1, 0));
var offset = CamMath.HeadingOf(cam) - CamMath.HeadingOf(phone);
Check(Math.Abs(((CamMath.HeadingOf(CamMath.Mul(CamMath.Yaw(offset), phone)) - CamMath.HeadingOf(cam)) % 360 + 540) % 360 - 180) < 0.01f, "recentering lines the phone up with the camera");
Check(Near(CamMath.Rotate(CamMath.PitchUp(30), new(0, 0, 1)), new(0, 0.5f, 0.8660254f)), "PitchUp(30) tilts the view up");
Check(Near(CamMath.RayThrough(CamMath.Yaw(0), 90, 1, 0.5f, 0.5f), new(0, 0, 1)) && Near(CamMath.RayThrough(CamMath.Yaw(0), 90, 1, 1, 0.5f), CamMath.Normalize(new(1, 0, 1), default))
    && Near(CamMath.RayThrough(CamMath.Yaw(0), 90, 1, 0.5f, 1), CamMath.Normalize(new(0, -1, 1), default)), "RayThrough: centre is forward, right edge right, bottom edge down");
Check(CamMath.VideoSize("1080p", false) == (1920, 1080) && CamMath.VideoSize("720p", true) == (720, 1280), "video sizes");
Check(CamMath.PreviewSize("Medium", false) == (960, 540) && CamMath.PreviewSize("Low", true) == (360, 640), "preview sizes");

// ---- pose parsing ----
var link = new PhoneLink();
Check(link.TakeInput("3,-1,0.5,-1,0,2,1,0", "test") && link.Input() is { Zoom: 2, MoveX: 0.5f, Gyro: null }, "input parses");
Check(link.TakeInput("2,0.5,0,0,0,1,1,1,0,0,1,0,1,0", "test") && link.Input() is { Gyro: { } g } && g.Forward == new Vector3(0, 0, 1), "gyro input parses");
Check(link.TakeLook() == (5, -0.5f) && link.TakeLook() == (0, 0), "drags add up until taken, then start again");
Check(!link.TakeInput("0,0,0,0,0,1,1", "test") && !link.TakeInput("0,0,0,0,0,1,1,1", "test") && !link.TakeInput("NaN,0,0,0,0,1,1,0", "test")
    && !link.TakeInput("0,0,0,0,0,1,1,1,0,0,0,0,1,0", "test"), "bad input is refused");
Check(link.Command("record") && link.Command("portrait") && link.Command("landscape") && !link.Command("rm -rf"), "only known commands");
Check(link.Command("teleport:0.25,0.75") && PhoneLink.TryTeleport("teleport:0.25,0.75", out var tx, out var ty) && tx == 0.25f && ty == 0.75f
    && !link.Command("teleport:2,0.5") && !link.Command("teleport:x,y") && !link.Command("teleport:0.5"), "teleport points parse, nothing off the picture");
link.DropCommands();

// ---- the HTTPS server ----
var addresses = Certificate.LocalAddresses();
Console.WriteLine($"     local addresses: {string.Join(", ", addresses)}");
var cert = Certificate.For(addresses, m => Console.WriteLine("     " + m));
Check(cert.HasPrivateKey, "certificate has its private key");
var port = 47890;
link = new PhoneLink();
using var server = new WebServer(port, cert, "abc234", link, () => null, m => Console.WriteLine("     server: " + m));
server.Start();
using var plainServer = new WebServer(port + 1, null, "abc234", link, () => null, m => Console.WriteLine("     server: " + m));
plainServer.Start();
using (var h = new HttpClient())
{
    var pr = await h.GetAsync($"http://127.0.0.1:{port + 1}/?k=abc234");
    Check(pr.IsSuccessStatusCode && (await pr.Content.ReadAsStringAsync()).Contains("Jib Cam"), "plain HTTP serves the page (no certificate warning)");
    var kv = await h.GetAsync($"http://127.0.0.1:{port + 1}/keepawake.mp4?k=abc234");
    Check(kv.IsSuccessStatusCode && (await kv.Content.ReadAsByteArrayAsync()).Length > 500, "the keep-awake video is served");
    foreach (var font in new[] { "barlow-bold", "barlow-xbold", "inconsolata" })
    {
        var fr = await h.GetAsync($"http://127.0.0.1:{port + 1}/fonts/{font}.woff2");
        var fb = await fr.Content.ReadAsByteArrayAsync();
        Check(fr.IsSuccessStatusCode && fb.Length > 1000 && fb[0] == (byte)'w' && fb[3] == (byte)'2' && fr.Headers.CacheControl?.MaxAge is not null, $"the game font {font} is served (no code needed, cached)");
    }
}
using var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, c, _, _) => c?.Subject == "CN=Jibbers Phone Cam" });
var baseUrl = $"https://127.0.0.1:{port}";
var pageRes = await http.GetAsync(baseUrl + "/?k=abc234");
var pageText = await pageRes.Content.ReadAsStringAsync();
Check(pageRes.StatusCode == HttpStatusCode.OK && pageText.Contains("deviceorientation"), "GET / serves the page over TLS");
Check((await http.GetAsync(baseUrl + "/?k=wrong")).StatusCode == HttpStatusCode.Forbidden, "a wrong code is refused");
link.SetStatus("{\"replay\":true}");
var poseRes = await http.PostAsync(baseUrl + "/input?k=abc234", new StringContent("0,0,0,0,0,1,1,0"));
Check(poseRes.StatusCode == HttpStatusCode.OK && await poseRes.Content.ReadAsStringAsync() == "{\"replay\":true}" && link.Connected, "POST /input answers the status and connects (over HTTPS)");
Check((await http.PostAsync(baseUrl + "/cmd?k=abc234&c=snap", null)).IsSuccessStatusCode && link.NextCommand(out var cmd) && cmd == "snap", "POST /cmd queues a press");
// Long-poll: a frame published later reaches a waiting request.
var sw = Stopwatch.StartNew();
var pending = http.GetAsync(baseUrl + "/frame?k=abc234&after=0");
await Task.Delay(150);
link.PublishFrame(new byte[] { 0xFF, 0xD8, 1, 2, 3 });
var frameRes = await pending;
var frameBytes = await frameRes.Content.ReadAsByteArrayAsync();
Check(frameRes.StatusCode == HttpStatusCode.OK && frameBytes.Length == 5 && frameRes.Headers.GetValues("X-Seq").First() == "1" && sw.ElapsedMilliseconds < 900,
    $"GET /frame waits for the next picture ({sw.ElapsedMilliseconds} ms)");
sw.Restart();
var none = await http.GetAsync(baseUrl + "/frame?k=abc234&after=1");
Check(none.StatusCode == HttpStatusCode.NoContent && sw.ElapsedMilliseconds >= 900, "GET /frame gives up after a second with nothing new");
// Throughput over one kept-alive connection.
sw.Restart();
for (var i = 0; i < 200; i++) await http.PostAsync(baseUrl + "/input?k=abc234", new StringContent("0.5,0,0,0,0,1,1,0"));
Check(sw.ElapsedMilliseconds < 4000 && link.TakeLook().Yaw == 100, $"200 inputs in {sw.ElapsedMilliseconds} ms, every drag counted");
Check((await http.GetAsync(baseUrl + "/clip?k=abc234")).StatusCode == HttpStatusCode.NotFound, "no clip yet: 404");
// The QR code's short link (capitals) goes on to the page with the code.
using (var noFollow = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, ServerCertificateCustomValidationCallback = (_, c, _, _) => c?.Subject == "CN=Jibbers Phone Cam" }))
{
    var redirect = await noFollow.GetAsync(baseUrl + "/ABC234");
    Check(redirect.StatusCode == HttpStatusCode.Found && redirect.Headers.Location?.OriginalString == "/?k=abc234", "GET /ABC234 sends on to /?k=abc234");
    Check((await noFollow.GetAsync(baseUrl + "/ABC235")).StatusCode == HttpStatusCode.Forbidden, "a wrong short code is refused");
}
// Numbered inputs: a late, older one adds its drag but doesn't undo the newer aim.
link.TakeLook();
await http.PostAsync(baseUrl + "/input?k=abc234&s=1000", new StringContent("1,0,0,0,0,2,1,1,0,0,1,0,1,0"));
await http.PostAsync(baseUrl + "/input?k=abc234&s=999", new StringContent("1,0,0,0,0,3,1,1,1,0,0,0,1,0"));
var latest = link.Input();
Check(latest?.Zoom == 2 && latest?.Gyro?.Forward.Z == 1 && link.TakeLook().Yaw == 2, "an older input arriving late keeps the newer aim, adds its drag");
Check((await http.PostAsync(baseUrl + "/audio?k=abc234&t=1", new ByteArrayContent(new byte[64]))).StatusCode == HttpStatusCode.NotFound, "no microphone upload any more");
// Timed aim: replayed a moment behind, between the samples around then, whenever they arrived.
{
    var aimLink = new PhoneLink();
    var t0 = aimLink.NowMs + 1000.0; // the phone's clock runs 1 s ahead of ours here
    aimLink.TakeInput(FormattableString.Invariant($"0,0,0,0,0,1,1,1,1,0,0,0,1,0,{t0}"), "test", 1);
    aimLink.TakeInput(FormattableString.Invariant($"0,0,0,0,0,1,1,1,0,0,1,0,1,0,{t0 + 20}"), "test", 2);
    var first = aimLink.AimNow();
    Check(first?.Forward.X == 1, "right after the samples, the aim is still the first one (replayed behind)");
    Thread.Sleep(PhoneLink.AimDelayMs + 10);
    var mid = aimLink.AimNow();
    Check(mid is { } m && m.Forward.Z > 0.5f && m.Forward.X >= 0, $"a moment later it has moved on to the newer one (forward {mid?.Forward.X:0.00},{mid?.Forward.Z:0.00})");
    // The page reloaded (its clock starts again near 0): its aim is taken, not ignored as old.
    aimLink.TakeInput("0,0,0,0,0,1,1,1,-1,0,0,0,1,0,50", "test", 3);
    aimLink.TakeInput("0,0,0,0,0,1,1,1,-1,0,0,0,1,0,70", "test", 4);
    Thread.Sleep(PhoneLink.AimDelayMs + 30);
    Check(aimLink.AimNow()?.Forward.X == -1, "after the page reloads, its new aim is followed");
    // Samples stop (an older page without times, say): the timed aim steps aside for the latest.
    Thread.Sleep(600);
    Check(aimLink.AimNow() is null, "no samples lately: the latest aim is used as it comes");
}

// ---- the MP4 encoder (Windows Media Foundation) ----
var mp4 = Path.Combine(Path.GetTempPath(), "phonecam-test.mp4");
try
{
    var st = ClipRecorder.EncodeForTest(mp4, 640, 360, 60);
    var size = new FileInfo(mp4).Length;
    Check(st.Written == 59 && st.Repeated == 19 && size > 1000, $"a constant 60 fps MP4: 40 frames given with gaps, 59 slots written, 19 repeats ({size / 1024} KB, {(st.Hardware != 0 ? "graphics card" : "software")} encoder)");
    File.Delete(mp4);
    st = ClipRecorder.EncodeForTest(mp4, 640, 360, 60, withSound: true);
    var bytes = File.ReadAllBytes(mp4);
    var hasSound = System.Text.Encoding.ASCII.GetString(bytes).Contains("mp4a");
    Check(st.Written == 59 && hasSound, $"with the game's sound: an AAC track as well ({bytes.Length / 1024} KB)");
    // Fast enough for 1080p at 60 fps (the encoder must keep up, or the clip repeats frames).
    File.Delete(mp4);
    var esw = Stopwatch.StartNew();
    st = ClipRecorder.EncodeForTest(mp4, 1920, 1080, 120, withSound: true, skip: false);
    var perFrame = esw.Elapsed.TotalMilliseconds / 120;
    Check(st.Written == 120 && perFrame < 1000.0 / 60, $"1080p60: {perFrame:0.0} ms a frame (under 16.7), {(st.Hardware != 0 ? "graphics card" : "software")} encoder");
    var keep = Path.Combine(Path.GetTempPath(), "phonecam-test-sound.mp4");
    File.Copy(mp4, keep, true);
}
finally { if (File.Exists(mp4)) File.Delete(mp4); }

// ---- The game's sound: the FMOD tap on the game's own fmodstudio.dll (a real mixer, no sound card) ----
var fmodDll = Path.Combine(Environment.GetEnvironmentVariable("JIBBERS_GAME") ?? @"C:\Program Files (x86)\Steam\steamapps\common\Jibbers",
    @"Jibbers_Data\Plugins\x86_64\fmodstudio.dll");
if (!File.Exists(fmodDll)) Console.WriteLine("skip FMOD tap: the game's fmodstudio.dll isn't installed");
else FmodTest.Run(fmodDll, Check);

// ---- NV12: the colours the encoder gets ----
unsafe
{
    // 4x2 BGRA, bottom-up: white, black, red, blue over two rows each the same.
    byte[] px = { 255,255,255,255, 0,0,0,255, 0,0,255,255, 255,0,0,255, 255,255,255,255, 0,0,0,255, 0,0,255,255, 255,0,0,255 };
    var nv = new byte[4 * 2 * 3 / 2];
    fixed (byte* d = nv) ClipRecorder.ToNv12(px, true, 4, 2, d);
    Check(nv[0] == 235 && nv[1] == 16 && Math.Abs(nv[2] - 63) <= 1 && Math.Abs(nv[3] - 32) <= 1, $"NV12 brightness: white 235, black 16, red 63, blue 32 ({nv[0]},{nv[1]},{nv[2]},{nv[3]})");
}

// ---- JPEG (Windows' encoder, off the game's thread) ----
using (var jpegEncoder = new PhoneCam.Imaging.JpegEncoder())
{
    int jw = 320, jh = 180;
    var bgra = new byte[jw * jh * 4];
    for (var i = 0; i < bgra.Length; i += 4) { bgra[i] = (byte)(i / 4 % jw); bgra[i + 1] = (byte)(i / 4 / jw); bgra[i + 2] = 200; bgra[i + 3] = 255; }
    var jsw = Stopwatch.StartNew();
    var jpeg = jpegEncoder.Encode(bgra, jw, jh, 0.7f);
    for (var i = 0; i < 20; i++) jpegEncoder.Encode(bgra, jw, jh, 0.7f);
    Check(jpeg.Length > 500 && jpeg[0] == 0xFF && jpeg[1] == 0xD8 && jpeg[^2] == 0xFF && jpeg[^1] == 0xD9, $"BGRA encodes to a JPEG ({jpeg.Length} bytes, {jsw.ElapsedMilliseconds / 21.0:0.0} ms each)");
    File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "phonecam-test.jpg"), jpeg);

    // The picture stream: one response, frames with their time.
    link.PublishFrame(jpeg, 1234);
    using var streamClient = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, c, _, _) => c?.Subject == "CN=Jibbers Phone Cam" });
    using var sres = await streamClient.GetAsync(baseUrl + "/stream?k=abc234", HttpCompletionOption.ResponseHeadersRead);
    var sstream = await sres.Content.ReadAsStreamAsync();
    async Task<byte[]> ReadExactly(int n) { var b = new byte[n]; var got = 0; while (got < n) { var r = await sstream.ReadAsync(b.AsMemory(got)); if (r == 0) throw new EndOfStreamException(); got += r; } return b; }
    var shead = await ReadExactly(8);
    var slen = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(shead);
    var sms = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(shead.AsSpan(4));
    var sbody = await ReadExactly(slen);
    var tsw = Stopwatch.StartNew();
    link.PublishFrame(new byte[] { 1, 2, 3 }, 5678);
    var shead2 = await ReadExactly(8);
    var second = await ReadExactly(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(shead2));
    Check(slen == jpeg.Length && sms == 1234 && sbody.SequenceEqual(jpeg) && second.Length == 3 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(shead2.AsSpan(4)) == 5678 && tsw.ElapsedMilliseconds < 500,
        $"GET /stream pushes each picture with its time ({tsw.ElapsedMilliseconds} ms to the next)");
}

// ---- QR codes: written as PNGs, decoded by OpenCV (python) ----
var qrDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "phonecam-qr");
Directory.CreateDirectory(qrDir);
// The links as the game shows them: capitals (alphanumeric mode), level M. The last one can't be: bytes.
var texts = new[] { "HTTPS://192.168.1.20:47830/K7Q2MX", "HTTPS://10.0.0.5:47830/ABCDEF", "HTTPS://192.168.100.200:47830/ZZZZZZ",
    "https://192.168.100.200:65000/?k=zzzzzz&extra=padding" };
for (var t = 0; t < texts.Length; t++)
{
    var qr = PhoneCam.Qr.QrCode.EncodeCompact(texts[t], out var version);
    File.WriteAllText(Path.Combine(qrDir, $"qr{t}.txt"), texts[t]);
    // Plain: black squares (checks the encoder alone).
    var n = qr.GetLength(0); var px = 8; var side = (n + 8) * px;
    var plain = new byte[side * side * 4];
    for (var y = 0; y < side; y++) for (var x = 0; x < side; x++)
    {
        int c = x / px - 4, r = y / px - 4; var dark = c >= 0 && r >= 0 && c < n && r < n && qr[r, c];
        var i = (y * side + x) * 4; plain[i] = plain[i + 1] = plain[i + 2] = (byte)(dark ? 0 : 255); plain[i + 3] = 255;
    }
    Png.Write(Path.Combine(qrDir, $"qr{t}-plain.png"), plain, side, side);
    // In game: the joined code on the cream chip, 125 px (1080p) with 6 px padding; drawn here at 1440p's 167 px.
    const int panel = 167, pad = 8, inner = panel - 2 * pad;
    var ink = PhoneCam.Qr.QrArt.DrawJoined(qr, inner, 0.6f, (0x2e, 0x22, 0x40));
    var card = new byte[panel * panel * 4];
    for (var y = 0; y < panel; y++) for (var x = 0; x < panel; x++)
    {
        var i = (y * panel + x) * 4;
        float cx = Math.Max(Math.Abs(x + 0.5f - panel / 2f) - (panel / 2f - 16), 0), cy = Math.Max(Math.Abs(y + 0.5f - panel / 2f) - (panel / 2f - 16), 0);
        var inside = Math.Sqrt(cx * cx + cy * cy) <= 16;
        byte cr = 32, cg = 32, cb = 32;
        if (inside) { cr = 253; cg = 245; cb = 227; }
        int ix = x - pad, iy = y - pad;
        if (inside && ix >= 0 && iy >= 0 && ix < inner && iy < inner)
        {
            var j = (iy * inner + ix) * 4; var al = ink[j + 3] / 255f;
            cr = (byte)(cr + (ink[j] - cr) * al); cg = (byte)(cg + (ink[j + 1] - cg) * al); cb = (byte)(cb + (ink[j + 2] - cb) * al);
        }
        card[i] = cr; card[i + 1] = cg; card[i + 2] = cb; card[i + 3] = 255;
    }
    Png.Write(Path.Combine(qrDir, $"qr{t}-styled.png"), card, panel, panel);
    Console.WriteLine($"     qr{t}: version {version} ({n}x{n}) \"{texts[t]}\"");
}

Console.WriteLine(failures == 0 ? "all passed" : $"{failures} failed");
return failures == 0 ? 0 : 1;

/// <summary>A minimal PNG writer (RGBA composited over a dark grey, like the game behind the card).</summary>
static class Png
{
    public static void Write(string path, byte[] rgba, int w, int h)
    {
        var raw = new byte[(w * 3 + 1) * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var s = (y * w + x) * 4; var d = y * (w * 3 + 1) + 1 + x * 3; var a = rgba[s + 3] / 255f;
                for (var k = 0; k < 3; k++) raw[d + k] = (byte)(rgba[s + k] * a + 32 * (1 - a));
            }
        using var ms = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(raw);
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length); f.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); f.Write(td);
            var crc = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(td)); f.Write(crc);
        }
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, w); System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = 8; ihdr[9] = 2;
        Chunk("IHDR", ihdr); Chunk("IDAT", ms.ToArray()); Chunk("IEND", Array.Empty<byte>());
    }
    static uint Crc(byte[] d)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in d) { c ^= b; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; }
        return c ^ 0xFFFFFFFFu;
    }
}

/// <summary>
/// Runs <see cref="FmodTap"/> the way the game does: a Studio system, its core system from
/// Studio_System_GetCoreSystem, the tap on the master group, a tone playing, the mix pulled with updates.
/// </summary>
static unsafe class FmodTest
{
    const string F = "fmodstudio.dll";
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_System_Create(out nint system, uint headerVersion);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_System_IsValid(nint system);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_System_GetCoreSystem(nint system, out nint core);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_System_Initialize(nint system, int maxChannels, uint studioFlags, uint flags, nint extra);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_System_Update(nint system);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_System_Release(nint system);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_System_SetOutput(nint system, int output);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_System_CreateDSPByType(nint system, int type, out nint dsp);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_System_PlayDSP(nint system, nint dsp, nint group, int paused, out nint channel);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_DSP_Release(nint dsp);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_DSP_SetParameterFloat(nint dsp, int index, float value);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_System_CreateChannelGroup(nint system, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string name, out nint group);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_System_LoadBankFile(nint system, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string file, uint flags, out nint bank);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_Bus_LockChannelGroup(nint bus);
    [System.Runtime.InteropServices.DllImport(F)] static extern int FMOD_Studio_Bus_GetChannelGroup(nint bus, out nint group);

    static nint Tone(nint core, nint group, float hz)
    {
        FMOD_System_CreateDSPByType(core, 2, out var osc); // a sine
        FMOD_DSP_SetParameterFloat(osc, 1, hz);
        FMOD_System_PlayDSP(core, osc, group, 0, out _);
        return osc;
    }

    /// <summary>The last 4096 frames the tap kept: their peak, and how many times the left side crosses zero.</summary>
    static (float Peak, int Crossings, bool Same) Last(FmodTap tap)
    {
        var buf = new float[2 * 4096];
        tap.Read(tap.Written - 4096, buf);
        var crossings = 0;
        for (var k = 1; k < 4096; k++) if ((buf[2 * k] >= 0) != (buf[2 * k - 2] >= 0)) crossings++;
        return (buf.Max(Math.Abs), crossings, Enumerable.Range(0, 4096).All(k => buf[2 * k] == buf[2 * k + 1]));
    }

    public static void Run(string dll, Action<bool, string> check)
    {
        System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(FmodTest).Assembly,
            (name, _, _) => name == F ? System.Runtime.InteropServices.NativeLibrary.Load(dll) : 0);
        var ver = FileVersionInfo.GetVersionInfo(dll);
        // FMOD's header version is the "2.3.12" of the DLL's version text as hex digits: 0x00020312.
        var parts = ver.FileVersion!.Split(' ')[0].Split('.').Select(int.Parse).ToArray();
        var header = Convert.ToUInt32($"{parts[0]}{parts[1]:00}{parts[2]:00}", 16);
        var created = FMOD_Studio_System_Create(out var studio, header);
        check(created == 0 && FMOD_Studio_System_IsValid(studio) != 0, $"FMOD Studio {ver.FileVersion} starts from the game's DLL (header {header:x8}, result {created})");
        check(FMOD_Studio_System_GetCoreSystem(studio, out var core) == 0 && core != 0, "its core system, from the Studio handle (as the mod gets it)");
        check(FMOD_System_SetOutput(core, 4) == 0 && FMOD_Studio_System_Initialize(studio, 32, 2, 0, 0) == 0, "no sound card: mixed only when updated (NOSOUND_NRT, synchronous)");
        FmodTap? tap = null;
        try
        {
            tap = FmodTap.Attach(core, fromSources: false, out var note);
            check(tap.Rate is 44100 or 48000, $"the tap is on the master group: {note}");
            var osc = Tone(core, 0, 220);
            for (var i = 0; i < 100; i++) FMOD_Studio_System_Update(studio);
            var got = tap.Written;
            var (peak, _, same) = Last(tap);
            check(got > 4096 && peak > 0.05f && peak <= 1.01f && same, $"the whole mix: the tap hears a tone, {got} frames, peak {peak:0.00}, left = right");
            var at = tap.IndexAt(Stopwatch.GetTimestamp());
            check(Math.Abs(at - got) < tap.Rate / 2, $"IndexAt(now) is about the end ({at} vs {got})");
            tap.Dispose();
            tap = null;
            FMOD_DSP_Release(osc);
            for (var i = 0; i < 10; i++) FMOD_Studio_System_Update(studio);
            check(true, "the tap comes off and the mixer carries on");

            // Only the sound-effect buses: a "radio" tone on a group that isn't a source never reaches the clip.
            tap = FmodTap.Attach(core, fromSources: true, out _);
            FMOD_System_CreateChannelGroup(core, "radio", out var radio);
            FMOD_System_CreateChannelGroup(core, "skis", out var skis);
            var music = Tone(core, radio, 220);
            for (var i = 0; i < 50; i++) FMOD_Studio_System_Update(studio);
            check(Last(tap).Peak == 0 && tap.Written > 4096, "the radio playing alone: the clip is silent");
            tap.AddSource(skis);
            var ski = Tone(core, skis, 1000);
            for (var i = 0; i < 50; i++) FMOD_Studio_System_Update(studio);
            var (p2, crossings, _) = Last(tap);
            var hz = crossings / 2.0 * tap.Rate / 4096;
            check(p2 > 0.5f && p2 <= 1.01f && Math.Abs(hz - 1000) < 30, $"skis and radio together: the clip has the skis only ({hz:0} Hz, peak {p2:0.00}; both would peak near 2)");
            tap.Dispose();
            tap = null;
            FMOD_DSP_Release(music);
            FMOD_DSP_Release(ski);

            // The game's own banks: which buses the clip hears.
            var banks = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(dll)!, @"..\..\StreamingAssets\Audio\Desktop"));
            if (!File.Exists(Path.Combine(banks, "Master.bank"))) Console.WriteLine("skip the game's buses: no Master.bank");
            else
            {
                check(FMOD_Studio_System_LoadBankFile(studio, Path.Combine(banks, "Master.strings.bank"), 0, out _) == 0
                    && FMOD_Studio_System_LoadBankFile(studio, Path.Combine(banks, "Master.bank"), 0, out _) == 0, "the game's banks load");
                var kept = FmodTap.SoundBuses(studio, out var leftOut);
                var names = kept.Select(b => b.Path[5..]).ToList();
                check(names.Contains("PLAYER Bus") && names.Contains("WIND Bus") && names.Contains("ENVIRONMENT Bus") && leftOut.Contains("MUSIC Bus")
                    && !names.Any(n => n.Contains("MUSIC") || n.StartsWith("UI")), $"the clip hears {string.Join(", ", names)}; not {string.Join(", ", leftOut)}");
                tap = FmodTap.Attach(core, fromSources: true, out _);
                foreach (var b in kept) FMOD_Studio_Bus_LockChannelGroup(b.Bus);
                for (var i = 0; i < 3; i++) FMOD_Studio_System_Update(studio);
                foreach (var b in kept)
                    if (FMOD_Studio_Bus_GetChannelGroup(b.Bus, out var g) == 0 && g != 0) tap.AddSource(g);
                for (var i = 0; i < 20; i++) FMOD_Studio_System_Update(studio);
                check(tap.Sources == kept.Count && tap.Written > 0, $"a source on each of the game's {kept.Count} buses, the mixer running");
                tap.Dispose();
                tap = null;
            }
        }
        catch (InvalidOperationException e) { check(false, $"FMOD tap: {e.Message}"); }
        finally
        {
            tap?.Dispose();
            check(FMOD_Studio_System_Release(studio) == 0, "FMOD shuts down cleanly");
        }
    }
}
