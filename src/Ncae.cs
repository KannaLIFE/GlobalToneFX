using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace GlobalToneFX;

/// <summary>
/// .ncae（NetEase Cloud Audio Effect）解码器 —— 本项目独立实现。
///
/// 仅采用「格式事实」，不复制任何第三方文字或代码：
///   · 格式事实来源 1：洛璃《逆向网易云音乐 NCAE 音效格式》(CC BY-NC-SA 4.0)
///   · 格式事实来源 2：本机 PC 客户端缓存样本
///     %LOCALAPPDATA%\NetEase\CloudMusic\audioeffect\*.ncae 实测
///
/// 与原文的差异（实测修正）：
///   原文称长度字段为「大端」，但 PC 客户端写出的样本是「小端」。
///   这里两种都试，按与实际剩余字节数是否吻合来判定，见 PickLength()。
///
/// 容器布局：
///   0..3    "NCAE" 魔数
///   4..7    密文字节数（BE 或 LE，见上）
///   8..15   保留
///   16      密钥块长度 keyLen
///   17..     key0[keyLen]
///   ...     密文 cipherLen 字节
///
/// 密钥派生：key0[4] 作掩码，去掉第 5 个字节后，其余各字节与掩码异或
/// 流密码  ：标准 RC4 KSA +「无置换」PRGA（S 盒冻结，双索引导出密钥流）
/// 解压    ：raw deflate（无 zlib / gzip 头）
/// 明文    ：UTF-8 JSON 参数（eq/bt/rvb/se/aev2…） 或 WAV(RIFF) 脉冲响应
/// </summary>
public static class Ncae
{
    public const string Extension = ".ncae";

    public sealed class Result
    {
        /// <summary>"json" 或 "wav"</summary>
        public string Kind;
        /// <summary>解压后的原始字节（WAV 时可直接落盘）</summary>
        public byte[] Payload;
        /// <summary>Kind=="json" 时为 UTF-8 文本</summary>
        public string Text;
        /// <summary>长度字段按哪种字节序解释</summary>
        public bool LittleEndian;
        public int KeyLength;
        public int CipherLength;
    }

    /// <summary>解码一个 .ncae 字节数组。</summary>
    public static Result Decode(byte[] b)
    {
        if (b == null || b.Length < 18)
            throw new InvalidDataException("文件过小，不是 .ncae");
        if (b[0] != (byte)'N' || b[1] != (byte)'C' || b[2] != (byte)'A' || b[3] != (byte)'E')
            throw new InvalidDataException("魔数不是 NCAE");

        int keyLen = b[16];
        if (keyLen < 2)
            throw new InvalidDataException("密钥块长度非法: " + keyLen);

        int cipherOff = 17 + keyLen;
        if (cipherOff > b.Length)
            throw new InvalidDataException("密钥块越界");
        int avail = b.Length - cipherOff;

        int lenBE = (b[4] << 24) | (b[5] << 16) | (b[6] << 8) | b[7];
        int lenLE = b[4] | (b[5] << 8) | (b[6] << 16) | (b[7] << 24);
        var (cipherLen, littleEndian) = PickLength(lenBE, lenLE, avail);

        byte[] plain = StreamDecrypt(b, cipherOff, cipherLen, keyLen);

        byte[] payload = Inflate(plain);

        // 明文只有两种形态：RIFF 容器 或 UTF-8 JSON
        if (payload.Length >= 4 &&
            payload[0] == (byte)'R' && payload[1] == (byte)'I' &&
            payload[2] == (byte)'F' && payload[3] == (byte)'F')
        {
            return new Result
            {
                Kind = "wav", Payload = payload, Text = null,
                LittleEndian = littleEndian, KeyLength = keyLen, CipherLength = cipherLen
            };
        }

        string text = new UTF8Encoding(false).GetString(payload);
        int q = 0;
        while (q < text.Length && char.IsWhiteSpace(text[q])) q++;
        if (q >= text.Length || text[q] != '{')
            throw new InvalidDataException("解压结果既不是 WAV 也不是 JSON（格式未识别）");

        return new Result
        {
            Kind = "json", Payload = payload, Text = text,
            LittleEndian = littleEndian, KeyLength = keyLen, CipherLength = cipherLen
        };
    }

    public static Result DecodeFile(string path) => Decode(File.ReadAllBytes(path));

    /// <summary>
    /// 长度字段的字节序判定：优先取与实际剩余字节数完全一致的那种；
    /// 都不一致时退而取「不超过剩余字节数」的那种。
    /// </summary>
    static (int len, bool le) PickLength(int lenBE, int lenLE, int avail)
    {
        bool beOk = lenBE > 0 && lenBE <= avail;
        bool leOk = lenLE > 0 && lenLE <= avail;

        if (leOk && lenLE == avail) return (lenLE, true);
        if (beOk && lenBE == avail) return (lenBE, false);
        if (leOk) return (lenLE, true);       // PC 客户端实测为小端，冲突时优先小端
        if (beOk) return (lenBE, false);
        throw new InvalidDataException($"长度字段不可用：BE={lenBE} LE={lenLE} 可用={avail}");
    }

    /// <summary>RC4 变体流解密：标准 KSA + 无置换 PRGA。</summary>
    static byte[] StreamDecrypt(byte[] b, int cipherOff, int cipherLen, int keyLen)
    {
        // 密钥派生：抽出第 5 个字节作掩码，其余逐字节异或
        byte mask = b[17 + 4];
        byte[] key = new byte[keyLen - 1];
        int k = 0;
        for (int i = 0; i < keyLen; i++)
        {
            if (i == 4) continue;
            key[k++] = (byte)(b[17 + i] ^ mask);
        }

        // KSA —— 与标准 RC4 一致，有交换
        int[] s = new int[256];
        for (int i = 0; i < 256; i++) s[i] = i;
        int j = 0;
        for (int i = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 0xFF;
            int t = s[i]; s[i] = s[j]; s[j] = t;
        }

        // PRGA —— 不交换，S 盒冻结，双索引导出密钥流
        byte[] plain = new byte[cipherLen];
        for (int p = 0; p < cipherLen; p++)
        {
            int b1 = s[(p + 1) & 0xFF];
            int ks = s[(s[(b1 + p + 1) & 0xFF] + b1) & 0xFF];
            plain[p] = (byte)(b[cipherOff + p] ^ ks);
        }
        return plain;
    }

    static byte[] Inflate(byte[] raw)
    {
        using var input = new MemoryStream(raw, 0, raw.Length, writable: false);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        deflate.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>把解码结果摘要成一行，供命令行打印。</summary>
    public static string Describe(Result r)
    {
        var sb = new StringBuilder();
        sb.Append(r.Kind == "wav" ? "WAV 脉冲响应" : "JSON 参数");
        sb.Append(" | 长度字段=").Append(r.LittleEndian ? "小端" : "大端");
        sb.Append(" | keyLen=").Append(r.KeyLength);
        sb.Append(" | cipher=").Append(r.CipherLength).Append("B");
        sb.Append(" | 明文=").Append(r.Payload.Length).Append("B");
        if (r.Kind == "wav" && r.Payload.Length >= 44)
        {
            int channels = BitConverter.ToInt16(r.Payload, 22);
            int sampleRate = BitConverter.ToInt32(r.Payload, 24);
            int bits = BitConverter.ToInt16(r.Payload, 34);
            sb.Append(" | 声道=").Append(channels)
              .Append(" 采样率=").Append(sampleRate)
              .Append(" 位深=").Append(bits);
        }
        return sb.ToString();
    }
}
