using System.Security.Cryptography;
using System.Text;

namespace FeatherCalendar.Core.Sync;

/// <summary>
/// 동기화 코드 하나로 '공간 이름'과 '암호 열쇠'를 따로 만들어 씀.
/// 서버에는 암호화된 내용만 올라가므로 서버(관리자 포함)에서도 내용을 볼 수 없음.
/// </summary>
public sealed class SyncCrypto
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; // 크록퍼드 32진수 (I·L·O·U 없음)
    private readonly byte[] _key;

    public SyncCrypto(string code)
    {
        Code = Normalize(code);
        if (!IsValid(Code)) throw new ArgumentException("동기화 코드가 올바르지 않아요");
        SpaceId = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("featherx-calendar/space/v1/" + Code)));
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(Code), 32,
            Encoding.UTF8.GetBytes("featherx-calendar"), Encoding.UTF8.GetBytes("enc/v1"));
    }

    public string Code { get; }
    public string SpaceId { get; }

    /// <summary>새 동기화 코드 (25자, 5자씩 끊어 보임)</summary>
    public static string NewCode()
    {
        var bytes = RandomNumberGenerator.GetBytes(25);
        var sb = new StringBuilder();
        for (int i = 0; i < 25; i++) sb.Append(Alphabet[bytes[i] & 31]);
        return Format(sb.ToString());
    }

    public static string Normalize(string code)
    {
        var sb = new StringBuilder();
        foreach (var raw in (code ?? "").ToUpperInvariant())
        {
            char c = raw switch { 'O' => '0', 'I' or 'L' => '1', _ => raw };
            if (Alphabet.IndexOf(c) >= 0) sb.Append(c);
        }
        return sb.ToString();
    }

    public static bool IsValid(string normalized) => normalized.Length == 25;

    public static string Format(string code)
    {
        var n = Normalize(code);
        return string.Join("-", Enumerable.Range(0, (n.Length + 4) / 5).Select(i => n.Substring(i * 5, Math.Min(5, n.Length - i * 5))));
    }

    /// <summary>암호화 (AES-256-GCM). 항목 아이디를 덧붙임 자료로 묶어 다른 항목에 옮겨 붙일 수 없게 함</summary>
    public string Encrypt(string itemId, string plainJson)
    {
        var plain = Encoding.UTF8.GetBytes(plainJson);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(_key, 16))
            aes.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(itemId));
        var all = new byte[1 + 12 + cipher.Length + 16];
        all[0] = 1;
        Buffer.BlockCopy(nonce, 0, all, 1, 12);
        Buffer.BlockCopy(cipher, 0, all, 13, cipher.Length);
        Buffer.BlockCopy(tag, 0, all, 13 + cipher.Length, 16);
        return Convert.ToBase64String(all);
    }

    public string? Decrypt(string itemId, string data)
    {
        try
        {
            var all = Convert.FromBase64String(data);
            if (all.Length < 29 || all[0] != 1) return null;
            var nonce = all.AsSpan(1, 12);
            var cipher = all.AsSpan(13, all.Length - 29);
            var tag = all.AsSpan(all.Length - 16, 16);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(_key, 16))
                aes.Decrypt(nonce, cipher, tag, plain, Encoding.UTF8.GetBytes(itemId));
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
