using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Game.Content.Loading;

// A single bounded stream, not a filesystem archive. No paths are extracted at runtime.
// The envelope only changes transport; LanguagePackLoader still owns all language semantics.
public static class LanguageBundle
{
    public const string FileName = "book.jyl";
    internal const int MaxText = 32 * 1024 * 1024;
    private const int MaxBody = MaxText + 256 * 1024;
    private const int Header = 13, Nonce = 12, Tag = 16, Checksum = 32;
    private static ReadOnlySpan<byte> Magic => "JYXLANG\x01"u8;
    private static readonly UTF8Encoding Strict = new(false, true);

    public static string KeyFile(string directory, string provider)
    {
        if (string.IsNullOrWhiteSpace(provider) || provider.Length > 128 ||
            provider.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.' or '_')))
            throw new FormatException("语言包 ID 无效。");
        return Path.Combine(directory, "jyx-" + provider + ".key");
    }

    public static void GenerateKey(string directory, string provider)
    {
        var path = KeyFile(directory, provider);
        Directory.CreateDirectory(directory);
        LanguagePackLoader.RejectLink(directory);
        Span<byte> secret = stackalloc byte[32];
        RandomNumberGenerator.Fill(secret);
        try
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(secret);
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    private static AesGcm Cipher(string? directory, string provider)
    {
        Span<byte> secret = stackalloc byte[32];
        try
        {
            if (directory == null) throw new FileNotFoundException();
            string path = KeyFile(directory, provider);
            LanguagePackLoader.RejectLink(directory);
            LanguagePackLoader.RejectLink(path);
            using var file = File.OpenRead(path);
            if (file.Length != secret.Length) throw new FormatException("授权文件长度不正确，请换用作者提供的密钥。");
            file.ReadExactly(secret);
            return new AesGcm(secret, Tag);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FormatException($"缺少或无法读取授权，请将作者提供的 jyx-{provider}.key 放入 launcher/language-keys 后重新扫描。");
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    private static byte[] Identity(string provider, string version, (string Target, string Version)? dependency) =>
        JsonSerializer.SerializeToUtf8Bytes(new[] { provider, version, dependency?.Target, dependency?.Version });

    private static void ValidateName(string name)
    {
        if (name is not ("manifest.json" or "sources.json"))
            _ = LanguagePackLoader.FileLanguage(name);
    }

    internal static byte[] Encode(string provider, string version, (string Target, string Version)? dependency,
        IReadOnlyDictionary<string, byte[]> files, string? keyDirectory)
    {
        if (files.Count is < 2 or > 1026 || files.Values.Sum(x => (long)x.Length) > MaxText)
            throw new FormatException("语言包超过分册数量或总字节上限。");
        using var data = new MemoryStream();
        byte[] identity = Identity(provider, version, dependency);
        using (var writer = new BinaryWriter(data, Strict, true))
        {
            writer.Write(identity.Length);
            writer.Write(identity);
            writer.Write(files.Count);
            foreach (var (name, bytes) in files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                ValidateName(name);
                writer.Write((byte)name.Length); // ASCII only, at most 200 bytes
                writer.Write(Strict.GetBytes(name));
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }
        var body = data.GetBuffer().AsSpan(0, checked((int)data.Length));
        if (body.Length > MaxBody) throw new FormatException("语言包体积超限。");
        var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(body.Length)];
        try
        {
            if (!BrotliEncoder.TryCompress(body, compressed, out int written, quality: 5, window: 22))
                throw new InvalidDataException("语言文件压缩失败。");
            bool encrypt = keyDirectory != null;
            var result = new byte[Header + written + (encrypt ? Nonce + Tag : Checksum)];
            Magic.CopyTo(result);
            result[8] = (byte)(encrypt ? 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(9), body.Length);
            if (encrypt)
            {
                using var cipher = Cipher(keyDirectory, provider);
                var nonce = result.AsSpan(Header, Nonce);
                RandomNumberGenerator.Fill(nonce);
                cipher.Encrypt(nonce, compressed.AsSpan(0, written), result.AsSpan(Header + Nonce, written),
                    result.AsSpan(result.Length - Tag), result.AsSpan(0, Header));
            }
            else
            {
                compressed.AsSpan(0, written).CopyTo(result.AsSpan(Header));
                SHA256.HashData(result.AsSpan(0, Header + written), result.AsSpan(Header + written));
            }
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(body);
            CryptographicOperations.ZeroMemory(compressed);
        }
    }

    internal static Dictionary<string, byte[]> Open(string path, string provider, string? version,
        (string Target, string Version)? dependency, string? keyDirectory)
    {
        if (string.IsNullOrWhiteSpace(version)) throw new FormatException("读取发布件需要 mod.json 版本。");
        using var stream = File.OpenRead(path);
        if (stream.Length < Header + Checksum || stream.Length > BrotliEncoder.GetMaxCompressedLength(MaxBody) + Header + Checksum)
            throw new FormatException("语言发布件长度异常，请重新取得完整文件。");
        byte[] file = new byte[(int)stream.Length];
        stream.ReadExactly(file);
        if (stream.ReadByte() != -1 || !file.AsSpan(0, 8).SequenceEqual(Magic) || file[8] > 1)
            throw new FormatException("语言发布件格式损坏或版本不支持。");
        int length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(9));
        if (length is <= 0 or > MaxBody) throw new FormatException("语言发布件解压长度超限。");
        byte[]? decrypted = null;
        byte[] body = new byte[length];
        try
        {
            ReadOnlySpan<byte> compressed;
            if (file[8] == 1)
            {
                using var cipher = Cipher(keyDirectory, provider);
                decrypted = new byte[file.Length - Header - Nonce - Tag];
                cipher.Decrypt(file.AsSpan(Header, Nonce), file.AsSpan(Header + Nonce, decrypted.Length),
                    file.AsSpan(file.Length - Tag), decrypted, file.AsSpan(0, Header));
                compressed = decrypted;
            }
            else
            {
                var source = file.AsSpan(0, file.Length - Checksum);
                if (!SHA256.HashData(source).AsSpan().SequenceEqual(file.AsSpan(source.Length)))
                    throw new FormatException("语言发布件校验失败，请重新取得完整文件。");
                compressed = source[Header..];
            }
            using var decoder = new BrotliDecoder();
            if (decoder.Decompress(compressed, body, out int used, out int bytes) != OperationStatus.Done ||
                used != compressed.Length || bytes != body.Length)
                throw new FormatException("语言发布件解压失败或存在多余数据。");
            return Decode(body, Identity(provider, version, dependency));
        }
        catch (CryptographicException)
        {
            throw new FormatException("语言发布件认证失败，请检查授权密钥及文件完整性。");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(body);
            if (decrypted != null) CryptographicOperations.ZeroMemory(decrypted);
        }
    }

    private static Dictionary<string, byte[]> Decode(byte[] data, byte[] expected)
    {
        using var reader = new BinaryReader(new MemoryStream(data, false), Strict);
        if (reader.ReadInt32() != expected.Length || !expected.AsSpan().SequenceEqual(reader.ReadBytes(expected.Length)))
            throw new FormatException("发布件与当前包名、版本或依赖不一致，请重新匹配发布版本。");
        int count = reader.ReadInt32(), remaining = MaxText;
        if (count is < 2 or > 1026) throw new FormatException("发布件分册数量异常。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string name = Strict.GetString(reader.ReadBytes(reader.ReadByte()));
            ValidateName(name);
            int length = reader.ReadInt32();
            if (!names.Add(name) || length < 0 || length > remaining || length > data.Length - reader.BaseStream.Position)
                throw new FormatException("语言发布件含重复文件或越界长度。");
            remaining -= length;
            files.Add(name, reader.ReadBytes(length));
        }
        if (reader.BaseStream.Position != data.Length) throw new FormatException("发布件包含未声明数据。");
        return files;
    }
}
