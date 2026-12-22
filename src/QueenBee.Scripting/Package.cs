using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using QueenBee.Contracts;

namespace QueenBee.Scripting;

public static class Schema
{
    public static JsonSchema Load(string name)
    {
        var a = typeof(Schema).Assembly;
        using var r = new StreamReader(a.GetManifestResourceStream(a.GetManifestResourceNames().Single(x => x.EndsWith(name + ".schema.json")))!);
        return JsonSchema.FromText(r.ReadToEnd());
    }
    public static void Require(JsonSchema schema, JsonNode? value)
    {
        if (!schema.Evaluate(JsonSerializer.SerializeToElement(value), new EvaluationOptions { RequireFormatValidation = true }).IsValid)
            throw new InvalidDataException("SCHEMA_REJECTED");
    }
    public static void Control(JsonObject msg, DateTimeOffset now)
    {
        Require(Load("run-control"), msg);
        var start = DateTimeOffset.Parse(msg["issuedAt"]!.ToString());
        var end = DateTimeOffset.Parse(msg["expiresAt"]!.ToString());
        if (start > now || end <= now || end <= start) throw new InvalidDataException("EXPIRED");
    }
}

public record Package(Manifest Manifest, string Digest, string Publisher, string Source, JsonObject Parameters)
{
    const int Max = 32 * 1024 * 1024;
    static readonly DateTimeOffset Epoch = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public static byte[] Read(string path)
    {
        if (Directory.Exists(path)) return Pack(path);
        if (new FileInfo(path).Length > Max + 1024 * 1024) throw new InvalidDataException("TOO_LARGE");
        return File.ReadAllBytes(path);
    }
    static void CheckName(string name)
    {
        if (!Regex.IsMatch(name, @"\A(?:(?:assets|modules)/[a-zA-Z0-9_.-]+(?:/[a-zA-Z0-9_.-]+)*\.(?:js|json|png|jpg|txt)|manifest\.json|parameters\.schema\.json|main\.js|icon\.png|signature\.json|checksums\.json)\z")
           || name.Length > 220 || name.Split('/').Any(x => x.StartsWith('.') || x.EndsWith('.') ||
            Regex.IsMatch(x, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            throw new InvalidDataException("UNSAFE_PATH");
    }
    static byte[] Checksums(SortedDictionary<string, byte[]> entries) =>
        JsonSerializer.SerializeToUtf8Bytes(entries.Where(x => x.Key is not ("signature.json" or "checksums.json"))
            .ToDictionary(x => x.Key, x => Wire.Hash(x.Value)));
    public static byte[] Pack(string dir, string? key = null, string? publisher = null)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false, MaxRecursionDepth = 12 };
        long total = 0;
        foreach (var f in Directory.EnumerateFileSystemEntries(dir, "*", options))
        {
            if (File.GetAttributes(f).HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("LINK");
            if (Directory.Exists(f) || Path.GetFileName(f) == ".DS_Store") continue;
            var name = Path.GetRelativePath(dir, f).Replace(Path.DirectorySeparatorChar, '/');
            CheckName(name);
            if (name is "checksums.json" or "signature.json" || files.Count >= 198 || (total += new FileInfo(f).Length) > Max)
                throw new InvalidDataException("PACKAGE_LIMIT");
            files.Add(name, File.ReadAllBytes(f));
        }
        files["checksums.json"] = Checksums(files);
        if (key != null)
        {
            using var signer = ECDsa.Create();
            signer.ImportFromPem(File.ReadAllText(key));
            if (signer.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7") throw new InvalidDataException("P256_REQUIRED");
            files["signature.json"] = JsonSerializer.SerializeToUtf8Bytes(new { publisher, signature = Convert.ToBase64String(signer.SignData(files["checksums.json"], HashAlgorithmName.SHA256)) });
        }
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            foreach (var (name, bytes) in files)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                entry.LastWriteTime = Epoch; entry.ExternalAttributes = 0;
                using var stream = entry.Open(); stream.Write(bytes);
            }
        }
        return output.ToArray();
    }
    public static Package Verify(byte[] blob, bool development, string trust)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var zip = new ZipArchive(new MemoryStream(blob), ZipArchiveMode.Read);
        if (zip.Entries.Count > 200) throw new InvalidDataException("COUNT");
        long length = 0;
        foreach (var e in zip.Entries)
        {
            CheckName(e.FullName);
            if (!names.Add(e.FullName) || ((e.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                (length += e.Length) > Max || e.Length > 200 * Math.Max(1, e.CompressedLength))
                throw new InvalidDataException("UNSAFE_ARCHIVE");
            var bytes = new byte[(int)e.Length];
            using var input = e.Open(); input.ReadExactly(bytes);
            if (input.ReadByte() != -1) throw new InvalidDataException("ZIP_SIZE");
            files.Add(e.FullName, bytes);
        }
        var hashes = Checksums(files);
        if (!files.TryGetValue("checksums.json", out var declared) || !hashes.SequenceEqual(declared))
            throw new InvalidDataException("INTEGRITY");
        var publisher = "UNSIGNED_DEV";
        if (files.TryGetValue("signature.json", out var raw))
        {
            var sig = JsonSerializer.Deserialize<JsonObject>(raw, Wire.Json)!;
            publisher = sig["publisher"]!.GetValue<string>();
            if (!Regex.IsMatch(publisher, @"\A[A-Za-z0-9_-]{1,64}\z") || publisher == "UNSIGNED_DEV") throw new InvalidDataException("PUBLISHER");
            var pem = Path.Combine(trust, publisher + ".pem");
            if (!File.Exists(pem)) throw new InvalidDataException("UNTRUSTED");
            using var verifier = ECDsa.Create();
            verifier.ImportFromPem(File.ReadAllText(pem));
            if (verifier.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7" ||
                !verifier.VerifyData(hashes, Convert.FromBase64String(sig["signature"]!.ToString()), HashAlgorithmName.SHA256))
                throw new InvalidDataException("SIGNATURE");
        }
        else if (!development) throw new InvalidDataException("UNSIGNED");
        var m = JsonSerializer.Deserialize<JsonObject>(files["manifest.json"], Wire.Json)!;
        Schema.Require(Schema.Load("manifest"), m);
        var manifest = m.Deserialize<Manifest>(Wire.Json)!;
        var parameters = JsonSerializer.Deserialize<JsonObject>(files["parameters.schema.json"], Wire.Json)!;
        if (parameters["type"]?.ToString() != "object" || parameters["additionalProperties"]?.GetValue<bool>() != false ||
            parameters["properties"] is not JsonObject props || props.Any(x => Regex.IsMatch(x.Key, "password|token|secret|otp|credential|验证码|密码", RegexOptions.IgnoreCase))
            || parameters.ToJsonString().Contains("\"$ref\"")) throw new InvalidDataException("PARAMETER_SCHEMA");
        _ = JsonSchema.FromText(parameters.ToJsonString());
        if (files["main.js"].Length > 512 * 1024) throw new InvalidDataException("ENTRY_SIZE");
        return new(manifest, Wire.Hash(blob), publisher, new UTF8Encoding(false, true).GetString(files["main.js"]), parameters);
    }
    public void ValidateLayer(JsonObject layer)
    {
        var schema = Parameters.DeepClone().AsObject();
        schema.Remove("required");
        Schema.Require(JsonSchema.FromText(schema.ToJsonString()), layer);
    }
    public JsonObject Freeze(params JsonObject[] layers)
    {
        var result = new JsonObject();
        foreach (var (k, v) in Parameters["properties"]!.AsObject()) if (v?["default"] is { } d) result[k] = d.DeepClone();
        foreach (var layer in layers) foreach (var (k, v) in layer) result[k] = v?.DeepClone();
        Schema.Require(JsonSchema.FromText(Parameters.ToJsonString()), result);
        return result;
    }
}
