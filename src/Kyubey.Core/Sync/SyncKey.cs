using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Kyubey.Sync;

/// <summary>
/// 묶음 열쇠 하나 (128비트). 묶음 번호 · 서버에 보이는 토큰 · 내용을 잠그는 열쇠가 다 여기서 갈라져 나온다.
/// 서버는 번호와 토큰만 보니 내용을 못 읽는다. 이걸 아는 기기는 다 읽고 쓸 수 있으니 남한테 보이면 안 된다.
/// </summary>
public sealed class SyncKey
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    /// <summary>풀었을 때 이보다 크면 안 받는다</summary>
    private const int MaxPlain = 64 * 1024 * 1024;
    /// <summary>헷갈리는 글자(0 · 1 · I · O)를 뺀 32자</summary>
    private const string Letters = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    private readonly byte[] key;
    private readonly byte[] box;

    public string Room { get; }
    public string Token { get; }

    private SyncKey(byte[] key)
    {
        this.key = key;
        Room = Convert.ToHexStringLower(Derive("room", 16));
        Token = Convert.ToHexStringLower(Derive("token", 32));
        box = Derive("box", 32);
    }

    public static SyncKey Create() => new(RandomNumberGenerator.GetBytes(16));

    private byte[] Derive(string what, int size) => HKDF.DeriveKey(HashAlgorithmName.SHA256, key, size, info: Encoding.UTF8.GetBytes("kyubey-sync/" + what));

    /// <summary>복구 코드 — 손으로 옮겨 적을 수 있게 네 글자씩 끊는다. 끝 네 자는 잘못 적은 걸 알아채는 몫</summary>
    public string Code
    {
        get
        {
            var text = Encode(key.Concat(SHA256.HashData(key).Take(4)).ToArray());
            return string.Join("-", text.Chunk(4).Select(c => new string(c)));
        }
    }

    /// <summary>복구 코드를 열쇠로. 잘못 적었으면 null</summary>
    public static SyncKey? Parse(string? code)
    {
        var bytes = Decode(new string((code ?? "").Where(c => c != '-' && !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray()));
        return bytes is { Length: 20 } && SHA256.HashData(bytes.AsSpan(0, 16)).AsSpan(0, 4).SequenceEqual(bytes.AsSpan(16)) ? new SyncKey(bytes[..16]) : null;
    }

    private static string Encode(byte[] bytes)
    {
        var sb = new StringBuilder();
        int held = 0, bits = 0;
        foreach (var b in bytes)
        {
            held = held << 8 | b;
            for (bits += 8; bits >= 5; bits -= 5)
                sb.Append(Letters[held >> (bits - 5) & 31]);
            held &= (1 << bits) - 1;
        }
        return bits > 0 ? sb.Append(Letters[held << (5 - bits) & 31]).ToString() : sb.ToString();
    }

    private static byte[]? Decode(string text)
    {
        var output = new List<byte>();
        int held = 0, bits = 0;
        foreach (var c in text)
        {
            var at = Letters.IndexOf(c);
            if (at < 0)
                return null;
            held = held << 5 | at;
            bits += 5;
            if (bits < 8)
                continue;
            bits -= 8;
            output.Add((byte)(held >> bits));
            held &= (1 << bits) - 1;
        }
        return output.ToArray();
    }

    /// <summary>눌러 담고 잠근다. what 은 무엇인지 — 풀 때 같은 걸 대야 풀려서, 딴 자리에 갖다 붙이지 못한다</summary>
    public byte[] Seal(byte[] plain, string what)
    {
        using var packed = new MemoryStream();
        using (var zip = new BrotliStream(packed, CompressionLevel.Fastest, true))
            zip.Write(plain);
        var output = new byte[NonceSize + packed.Length + TagSize];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(box, TagSize);
        aes.Encrypt(nonce, packed.GetBuffer().AsSpan(0, (int)packed.Length), output.AsSpan(NonceSize, (int)packed.Length), output.AsSpan(output.Length - TagSize), Encoding.UTF8.GetBytes(what));
        return output;
    }

    /// <summary>푼다. 열쇠가 다르거나 누가 건드렸으면 CryptographicException</summary>
    public byte[] Open(byte[] boxed, string what)
    {
        if (boxed.Length < NonceSize + TagSize)
            throw new CryptographicException("너무 짧아");
        var packed = new byte[boxed.Length - NonceSize - TagSize];
        using (var aes = new AesGcm(box, TagSize))
            aes.Decrypt(boxed.AsSpan(0, NonceSize), boxed.AsSpan(NonceSize, packed.Length), boxed.AsSpan(boxed.Length - TagSize), packed, Encoding.UTF8.GetBytes(what));
        using var zip = new BrotliStream(new MemoryStream(packed), CompressionMode.Decompress);
        using var plain = new MemoryStream();
        var buffer = new byte[81920];
        for (int n; (n = zip.Read(buffer)) > 0;)
        {
            plain.Write(buffer, 0, n);
            if (plain.Length > MaxPlain)
                throw new CryptographicException("너무 커");
        }
        return plain.ToArray();
    }
}
