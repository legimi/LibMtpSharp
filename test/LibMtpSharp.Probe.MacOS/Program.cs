using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using LibMtpSharpStandardMacOS;
using LibMtpSharpStandardMacOS.Enums;
using LibMtpSharpStandardMacOS.Exceptions;
using LibMtpSharpStandardMacOS.Structs;

const ushort AmazonVendorId = 0x1949;
const int ThroughputSize = 5 * 1024 * 1024;
const string TestBook = "probe-test.azw";
const string PartialName = "probe.azw.partial";
const string RenamedName = "probe.azw";
const string ThroughputName = "probe-throughput.bin";
const string CancelName = "probe-cancel.bin";
var probeNames = new[] { TestBook, PartialName, RenamedName, ThroughputName, CancelName };

var summary = new List<string>();
var created = new List<uint>();

ResolveNativeLibrary();

summary.Add($"arch={RuntimeInformation.ProcessArchitecture} os={RuntimeInformation.OSDescription}");

using var rawDevices = new RawDeviceList();
var kindleRaw = rawDevices.Where(d => d.DeviceEntry.VendorId == AmazonVendorId).Cast<RawDevice?>().FirstOrDefault();
if (kindleRaw == null)
{
    Console.WriteLine("No Amazon (0x1949) MTP device found.");
    return 1;
}

var raw = kindleRaw.Value;
Log($"Device: {raw}");
summary.Add($"device={raw}");

// No Dispose on the device on purpose: closing it resets USB and the Kindle disappears for ~10 s.
var device = new OpenedMtpDevice(ref raw, cached: false);
// The finalizer calls ReleaseDevice (USB reset), which would also make the Kindle disappear at process exit.
GC.SuppressFinalize(device);

foreach (var cap in Enum.GetValues<DeviceCapability>())
{
    var supported = Step($"CheckCapability({cap})", () => device.CheckCapability(cap).ToString());
    summary.Add($"cap.{cap}={supported}");
}

var storage = device.GetStorages().First();
var storageId = storage.Id;
Log($"Storage {storageId} free={storage.FreeSpaceInBytes} max={storage.MaxCapacity}");

uint docsId = 0;
const uint RootFolderId = 0xFFFFFFFF;
// libmtp's file listing never contains folders, so folders come from folder listings.
var documents = device.ListFolder(storageId, RootFolderId).FirstOrDefault(f => f.IsFolder && f.Name == "documents");
if (documents == null)
{
    Log("No documents folder found.");
    return Finish(2);
}

docsId = documents.ItemId;
IReadOnlyList<MtpObjectInfo> listing = null;
Step("GetFileListing", () =>
{
    listing = device.GetFileListing();
    return $"{listing.Count} objects, folders={listing.Count(f => f.IsFolder)}";
}, "listing");

if (listing == null)
    return Finish(2);

var firstBook = listing.FirstOrDefault(f => f.ParentId == docsId && f.IsFolder == false
                                            && f.Name.EndsWith(".azw", StringComparison.OrdinalIgnoreCase)
                                            && probeNames.Contains(f.Name) == false);
if (firstBook == null)
{
    Log("No .azw book in documents.");
    return Finish(2);
}

Log($"First book: {firstBook.Name} id={firstBook.ItemId} size={firstBook.Size} mod={firstBook.ModificationDate}");

byte[] bookHead = null;
Step("GetPartialObject(book, 0, 65536)", () =>
{
    bookHead = device.GetPartialObject(firstBook.ItemId, 0, 65536);
    var at60 = bookHead.Length >= 68 ? bookHead.Skip(60).Take(8).ToArray() : Array.Empty<byte>();
    return $"len={bookHead.Length} first8={Hex(bookHead.Take(8).ToArray())} @60={Hex(at60)} ascii@60={Encoding.ASCII.GetString(at60)}";
}, "partialRead");

// Everything below operates only on probe-created files.
byte[] bookBytes = null;
Step("Read whole book (GetFileToByteArray)", () =>
{
    bookBytes = device.GetFileToByteArray(firstBook.ItemId);
    return $"{bookBytes.Length} bytes";
});

uint testId = 0;
if (bookBytes != null)
{
    testId = Upload(TestBook, bookBytes, "uploadTestCopy");
    if (testId != 0)
    {
        var before = ModDate(TestBook);
        Log($"modificationdate before patch: {Describe(before)}");
        Thread.Sleep(2100);
        var patch = new byte[] { 0x50, 0x52, 0x4F, 0x42, 0x45, 0x30, 0x31, 0x32 };
        Step("SendPartialObject(copy, 0, 8 bytes)", () =>
        {
            device.SendPartialObject(testId, 0, patch);
            return "ok";
        }, "inPlaceWrite");
        Step("GetPartialObject(copy, 0, 8) verify", () =>
        {
            var back = device.GetPartialObject(testId, 0, 8);
            return $"read={Hex(back)} match={back.SequenceEqual(patch)}";
        }, "inPlaceVerify");
        var after = ModDate(TestBook);
        Log($"modificationdate after patch: {Describe(after)}");
        summary.Add($"modDate.afterPartialWrite: before={Describe(before)} after={Describe(after)} changed={before != after}");
    }
}

var partialData = bookHead ?? new byte[1024];
var partialId = Upload(PartialName, partialData, "uploadPartialName");
if (partialId != 0)
{
    var before = ModDate(PartialName);
    Thread.Sleep(2100);
    Step($"SetFileName({PartialName} -> {RenamedName})", () =>
    {
        device.SetFileName(partialId, RenamedName);
        return "ok";
    }, "rename");
    var l = device.GetFileListing();
    var renamed = l.Where(f => f.ParentId == docsId && probeNames.Contains(f.Name)).ToList();
    Log("Listing after rename: " + string.Join(", ", renamed.Select(f => $"{f.Name}(id={f.ItemId},size={f.Size})")));
    var afterRename = ModDate(RenamedName);
    Log($"modificationdate before rename: {Describe(before)}, after rename: {Describe(afterRename)}");
    summary.Add($"modDate.afterRename: before={Describe(before)} after={Describe(afterRename)}");
    summary.Add($"rename.visible={renamed.Any(f => f.ItemId == partialId && f.Name == RenamedName)}");
}

var payload = new byte[ThroughputSize];
new Random(1).NextBytes(payload);
var throughputId = 0u;
{
    var sw = Stopwatch.StartNew();
    throughputId = Upload(ThroughputName, payload, "writeThroughput", sw);
    if (throughputId != 0)
    {
        var mbps = ThroughputSize / 1048576.0 / Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        summary.Add($"writeThroughput.MBps={mbps:F2}");
        Log($"Write throughput {mbps:F2} MB/s");
        Step("Read 5 MB back", () =>
        {
            var rs = Stopwatch.StartNew();
            var ms = new MemoryStream();
            device.GetFileToStream(throughputId, ms, () => false);
            var rmbps = ms.Length / 1048576.0 / Math.Max(rs.Elapsed.TotalSeconds, 0.001);
            summary.Add($"readThroughput.MBps={rmbps:F2}");
            return $"{ms.Length} bytes, {rmbps:F2} MB/s, identical={ms.ToArray().SequenceEqual(payload)}";
        }, "readThroughput");

        Step("GetFileToStream cancelled after first chunk", () =>
        {
            var sink = new CountingStream();
            try
            {
                device.GetFileToStream(throughputId, sink, () => sink.Total > 0);
                return $"completed without error, bytes={sink.Total}";
            }
            catch (Exception e)
            {
                return $"threw {DescribeError(e)}, first chunk bytes={sink.Total}, writes={sink.Writes}";
            }
        }, "downloadCancel");
        Step("Listing after download cancel (session alive?)", () => $"{device.GetFileListing().Count} objects", "afterDownloadCancel");
    }
}

Step("SendFileFromStream cancelled at half", () =>
{
    var src = new CancelAtStream(payload, ThroughputSize / 2);
    try
    {
        var id = device.SendFileFromStream(src, CancelName, (ulong)ThroughputSize, storageId, docsId, () => src.Cancelled);
        created.Add(id);
        return $"completed without error id={id}, read={src.Position}";
    }
    catch (Exception e)
    {
        return $"threw {DescribeError(e)}, source read={src.Position}";
    }
}, "uploadCancel");
Step("Listing after upload cancel", () =>
{
    var l = device.GetFileListing();
    var left = l.Where(f => f.ParentId == docsId && f.Name == CancelName).ToList();
    foreach (var f in left)
        created.Add(f.ItemId);
    return left.Count == 0
        ? $"{l.Count} objects, no {CancelName} left"
        : $"{l.Count} objects, left: " + string.Join(", ", left.Select(f => $"{f.Name} id={f.ItemId} size={f.Size}"));
}, "afterUploadCancel");

Step(".sdr folders with >=2 .mbs/.mbp files", () =>
{
    var l = device.GetFileListing();
    var sdrFolders = device.ListFolder(storageId, docsId)
        .Where(f => f.IsFolder && f.Name.EndsWith(".sdr", StringComparison.OrdinalIgnoreCase))
        .ToList();
    summary.Add($"listFolder.documents.sdrFolders={sdrFolders.Count}");
    var sb = new StringBuilder();
    foreach (var sdr in sdrFolders)
    {
        var files = l.Where(f => f.ParentId == sdr.ItemId &&
                                 (f.Name.EndsWith(".mbs", StringComparison.OrdinalIgnoreCase)
                                  || f.Name.EndsWith(".mbp", StringComparison.OrdinalIgnoreCase))).ToList();
        if (files.Count < 2)
            continue;
        sb.AppendLine($"  {sdr.Name}: " + string.Join("; ", files.Select(f => $"{f.Name} size={f.Size} mod={Describe(f.ModificationDate)}")));
    }
    return sb.Length == 0 ? "none found" : Environment.NewLine + sb.ToString().TrimEnd();
}, "sdr");

return Finish(0);

int Finish(int code)
{
    Step("Cleanup", () =>
    {
        var l = device.GetFileListing();
        var ids = created.Concat(l.Where(f => f.ParentId == docsId && probeNames.Contains(f.Name)).Select(f => f.ItemId))
            .Distinct().ToList();
        var failed = 0;
        foreach (var id in ids)
        {
            try
            {
                device.DeleteObject(id);
            }
            catch (Exception e)
            {
                failed++;
                Log($"  delete {id} failed: {e.Message}");
            }
        }
        var left = device.GetFileListing().Count(f => f.ParentId == docsId && probeNames.Contains(f.Name));
        summary.Add($"cleanup.leftover={left}");
        return $"deleted {ids.Count - failed}/{ids.Count}, leftover probe files: {left}";
    });

    Console.WriteLine();
    Console.WriteLine("==== SUMMARY (paste into Redmine) ====");
    foreach (var s in summary)
        Console.WriteLine(s);
    Console.WriteLine("======================================");
    return code;
}

uint Upload(string name, byte[] data, string key, Stopwatch external = null)
{
    uint id = 0;
    Step($"SendFileFromStream({name}, {data.Length} bytes)", () =>
    {
        id = device.SendFileFromStream(new MemoryStream(data), name, (ulong)data.Length, storageId, docsId, () => false);
        created.Add(id);
        return $"id={id}";
    }, key);
    external?.Stop();
    return id;
}

long ModDate(string name)
{
    var f = device.GetFileListing().FirstOrDefault(x => x.ParentId == docsId && x.Name == name);
    return f == null ? -1 : f.ModificationDate;
}

string Describe(long raw)
{
    if (raw < 0)
        return "n/a";
    try
    {
        return $"raw={raw} unix={DateTimeOffset.FromUnixTimeSeconds(raw):u}";
    }
    catch (ArgumentOutOfRangeException)
    {
        return $"raw={raw} (out of Unix range)";
    }
}

string DescribeError(Exception e) =>
    e is MtpOperationException m
        ? $"MtpOperationException: {m.Message} [stack: {string.Join(" | ", m.ErrorStack)}]"
        : $"{e.GetType().Name}: {e.Message}";

string Hex(byte[] b) => BitConverter.ToString(b);

string Step(string name, Func<string> action, string summaryKey = null)
{
    var sw = Stopwatch.StartNew();
    string result;
    try
    {
        result = action();
    }
    catch (Exception e)
    {
        result = "FAILED " + DescribeError(e);
    }
    Log($"{name}: {result} [{sw.ElapsedMilliseconds} ms]");
    if (summaryKey != null)
        summary.Add($"{summaryKey}: {result} [{sw.ElapsedMilliseconds} ms]");
    return result;
}

void Log(string message) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {message}");

void ResolveNativeLibrary()
{
    NativeLibrary.SetDllImportResolver(typeof(OpenedMtpDevice).Assembly, (name, _, _) =>
    {
        if (name.StartsWith("libmtp") == false)
            return IntPtr.Zero;
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("LIBMTP_PATH"),
            Path.Combine(AppContext.BaseDirectory, name),
            "/opt/homebrew/lib/" + name,
            "/usr/local/lib/" + name
        };
        foreach (var c in candidates)
            if (string.IsNullOrEmpty(c) == false && File.Exists(c) && NativeLibrary.TryLoad(c, out var h))
            {
                var real = new FileInfo(c).ResolveLinkTarget(true)?.FullName ?? c;
                Console.WriteLine($"Loaded {c}");
                summary.Add($"libmtp={c} (real: {real}, {new FileInfo(real).Length} bytes){(c.StartsWith("/opt/homebrew") || c.StartsWith("/usr/local") ? " FALLBACK, NOT the app's libmtp" : "")}");
                return h;
            }
        return IntPtr.Zero;
    });
}

class CountingStream : Stream
{
    public long Total;
    public int Writes;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => Total;
    public override long Position { get => Total; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count)
    {
        Total += count;
        Writes++;
    }
}

class CancelAtStream : MemoryStream
{
    private readonly long _limit;
    public CancelAtStream(byte[] data, long limit) : base(data) => _limit = limit;
    public bool Cancelled => Position >= _limit;
}
