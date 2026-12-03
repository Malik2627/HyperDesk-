using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// Self-contained ISO/IEC 18004 QR Code SVG generator (Versions 1..15, Byte mode, ECC-L / ECC-M).
/// Used so the laptop pairing QR works 100% locally and offline without calling external QR APIs.
/// </summary>
public static class QrCodeSvg
{
    // (TotalDataCodewords, EcCodewordsPerBlock, Group1Blocks, Group1DataCw, Group2Blocks, Group2DataCw) for ECC Level M (Versions 1..15)
    private static readonly (int TotalData, int EcPerBlock, int G1Blocks, int G1Data, int G2Blocks, int G2Data)[] EccM =
    [
        default,
        (16,  10, 1, 16, 0, 0),  // V1
        (28,  16, 1, 28, 0, 0),  // V2
        (44,  26, 1, 44, 0, 0),  // V3
        (64,  18, 2, 32, 0, 0),  // V4
        (86,  24, 2, 43, 0, 0),  // V5
        (108, 16, 4, 27, 0, 0),  // V6
        (124, 18, 4, 31, 0, 0),  // V7
        (154, 22, 2, 38, 2, 39), // V8
        (182, 22, 3, 36, 2, 37), // V9
        (216, 26, 4, 43, 1, 44), // V10
        (254, 30, 1, 50, 4, 51), // V11
        (290, 22, 6, 36, 2, 37), // V12
        (334, 22, 8, 37, 1, 38), // V13
        (365, 24, 4, 40, 5, 41), // V14
        (415, 24, 5, 41, 5, 42), // V15
    ];

    private static readonly int[][] AlignmentPositions =
    [
        [],
        [],                     // V1
        [6, 18],                // V2
        [6, 22],                // V3
        [6, 26],                // V4
        [6, 30],                // V5
        [6, 34],                // V6
        [6, 22, 38],            // V7
        [6, 24, 42],            // V8
        [6, 26, 46],            // V9
        [6, 28, 50],            // V10
        [6, 30, 54],            // V11
        [6, 32, 58],            // V12
        [6, 34, 62],            // V13
        [6, 26, 46, 66],        // V14
        [6, 26, 48, 70],        // V15
    ];

    private static readonly int[] RemainderBits = [0, 0, 7, 7, 7, 7, 7, 0, 0, 0, 0, 0, 0, 3, 3, 3];

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static QrCodeSvg()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0) x ^= 0x11D;
        }
        for (int i = 255; i < 512; i++) GfExp[i] = GfExp[i - 255];
    }

    private static byte GfMul(byte a, byte b) => (a == 0 || b == 0) ? (byte)0 : GfExp[GfLog[a] + GfLog[b]];

    public static string GenerateSvg(string text, int quietZone = 3)
    {
        var (matrix, size) = Encode(text);
        int total = size + quietZone * 2;
        var sb = new StringBuilder(size * size * 8);
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {total}\" shape-rendering=\"crispEdges\">");
        sb.Append($"<rect width=\"{total}\" height=\"{total}\" fill=\"#ffffff\"/>");
        sb.Append("<path fill=\"#111827\" d=\"");
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                if (!matrix[r, c]) continue;
                int x = c + quietZone;
                int y = r + quietZone;
                sb.Append($"M{x},{y}h1v1h-1z");
            }
        }
        sb.Append("\"/></svg>");
        return sb.ToString();
    }

    public static (bool[,] Matrix, int Size) Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        int version = -1;
        for (int v = 1; v < EccM.Length; v++)
        {
            int countBits = v <= 9 ? 8 : 16;
            int bitCapacity = EccM[v].TotalData * 8;
            if (4 + countBits + bytes.Length * 8 <= bitCapacity)
            {
                version = v;
                break;
            }
        }
        if (version < 0) throw new ArgumentException("Payload too long for QR V15 ECC-M.");

        var spec = EccM[version];
        var bits = new List<int>(spec.TotalData * 8);
        void AppendBits(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) bits.Add((value >> i) & 1);
        }

        // Byte mode: 0100
        AppendBits(0b0100, 4);
        AppendBits(bytes.Length, version <= 9 ? 8 : 16);
        foreach (byte b in bytes) AppendBits(b, 8);

        int maxBits = spec.TotalData * 8;
        int term = Math.Min(4, maxBits - bits.Count);
        AppendBits(0, term);
        while (bits.Count % 8 != 0) bits.Add(0);

        byte[] padBytes = [0xEC, 0x11];
        int padIdx = 0;
        while (bits.Count < maxBits)
        {
            AppendBits(padBytes[padIdx % 2], 8);
            padIdx++;
        }

        var dataCw = new byte[spec.TotalData];
        for (int i = 0; i < dataCw.Length; i++)
        {
            int val = 0;
            for (int b = 0; b < 8; b++) val = (val << 1) | bits[i * 8 + b];
            dataCw[i] = (byte)val;
        }

        // Split into blocks and compute Reed-Solomon EC codewords
        int totalBlocks = spec.G1Blocks + spec.G2Blocks;
        var dataBlocks = new byte[totalBlocks][];
        var ecBlocks = new byte[totalBlocks][];
        var gen = BuildGenerator(spec.EcPerBlock);
        int offset = 0;
        for (int b = 0; b < totalBlocks; b++)
        {
            int len = b < spec.G1Blocks ? spec.G1Data : spec.G2Data;
            var block = new byte[len];
            Array.Copy(dataCw, offset, block, 0, len);
            offset += len;
            dataBlocks[b] = block;
            ecBlocks[b] = ComputeRemainder(block, gen);
        }

        // Interleave data codewords then EC codewords
        var codewords = new List<byte>(spec.TotalData + totalBlocks * spec.EcPerBlock);
        int maxDataLen = Math.Max(spec.G1Data, spec.G2Data);
        for (int i = 0; i < maxDataLen; i++)
            for (int b = 0; b < totalBlocks; b++)
                if (i < dataBlocks[b].Length) codewords.Add(dataBlocks[b][i]);
        for (int i = 0; i < spec.EcPerBlock; i++)
            for (int b = 0; b < totalBlocks; b++)
                codewords.Add(ecBlocks[b][i]);

        var allBits = new List<bool>(codewords.Count * 8 + RemainderBits[version]);
        foreach (byte cw in codewords)
            for (int i = 7; i >= 0; i--) allBits.Add(((cw >> i) & 1) != 0);
        for (int i = 0; i < RemainderBits[version]; i++) allBits.Add(false);

        int size = 17 + 4 * version;
        var baseModules = new bool[size, size];
        var isFunction = new bool[size, size];
        DrawFunctionPatterns(version, size, baseModules, isFunction);
        DrawCodewords(size, baseModules, isFunction, allBits);

        int bestMask = 0;
        int bestPenalty = int.MaxValue;
        bool[,] bestMatrix = baseModules;
        for (int mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[,])baseModules.Clone();
            ApplyMask(size, candidate, isFunction, mask);
            DrawFormatBits(size, candidate, mask); // ECC-M = 00
            if (version >= 7) DrawVersionBits(version, size, candidate);
            int p = PenaltyScore(size, candidate);
            if (p < bestPenalty)
            {
                bestPenalty = p;
                bestMask = mask;
                bestMatrix = candidate;
            }
        }

        return (bestMatrix, size);
    }

    private static byte[] BuildGenerator(int degree)
    {
        var poly = new byte[degree];
        poly[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                poly[j] = GfMul(poly[j], root);
                if (j + 1 < degree) poly[j] ^= poly[j + 1];
            }
            root = GfMul(root, 2);
        }
        return poly;
    }

    private static byte[] ComputeRemainder(byte[] data, byte[] gen)
    {
        var rem = new byte[gen.Length];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, rem.Length - 1);
            rem[^1] = 0;
            for (int i = 0; i < gen.Length; i++)
                rem[i] ^= GfMul(gen[i], factor);
        }
        return rem;
    }

    private static void DrawFunctionPatterns(int version, int size, bool[,] m, bool[,] f)
    {
        // Timing patterns
        for (int i = 0; i < size; i++)
        {
            SetFn(6, i, i % 2 == 0, m, f);
            SetFn(i, 6, i % 2 == 0, m, f);
        }

        // Three finder patterns + separators
        DrawFinder(0, 0, size, m, f);
        DrawFinder(0, size - 7, size, m, f);
        DrawFinder(size - 7, 0, size, m, f);

        // Alignment patterns
        var pos = AlignmentPositions[version];
        for (int i = 0; i < pos.Length; i++)
        {
            for (int j = 0; j < pos.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == pos.Length - 1) || (i == pos.Length - 1 && j == 0))
                    continue;
                DrawAlignment(pos[i], pos[j], m, f);
            }
        }

        // Reserve format bits (set to false now, filled later)
        for (int i = 0; i <= 8; i++)
        {
            if (i != 6)
            {
                SetFn(8, i, false, m, f);
                SetFn(i, 8, false, m, f);
            }
        }
        for (int i = size - 8; i < size; i++)
        {
            SetFn(8, i, false, m, f);
            SetFn(i, 8, false, m, f);
        }
        SetFn(size - 8, 8, true, m, f); // dark module

        // Reserve version info for V7+
        if (version >= 7)
        {
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    SetFn(size - 11 + j, i, false, m, f);
                    SetFn(i, size - 11 + j, false, m, f);
                }
            }
        }
    }

    private static void DrawFinder(int row, int col, int size, bool[,] m, bool[,] f)
    {
        for (int dr = -1; dr <= 7; dr++)
        {
            for (int dc = -1; dc <= 7; dc++)
            {
                int r = row + dr, c = col + dc;
                if (r < 0 || r >= size || c < 0 || c >= size) continue;
                int dist = Math.Max(Math.Abs(dr - 3), Math.Abs(dc - 3));
                bool dark = dist != 2 && dist != 4;
                SetFn(r, c, dark, m, f);
            }
        }
    }

    private static void DrawAlignment(int centerR, int centerC, bool[,] m, bool[,] f)
    {
        for (int dr = -2; dr <= 2; dr++)
            for (int dc = -2; dc <= 2; dc++)
                SetFn(centerR + dr, centerC + dc, Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1, m, f);
    }

    private static void SetFn(int r, int c, bool dark, bool[,] m, bool[,] f)
    {
        m[r, c] = dark;
        f[r, c] = true;
    }

    private static void DrawCodewords(int size, bool[,] m, bool[,] f, List<bool> bits)
    {
        int idx = 0;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                bool upward = ((right + 1) & 2) == 0;
                int r = upward ? size - 1 - vert : vert;
                for (int j = 0; j < 2; j++)
                {
                    int c = right - j;
                    if (!f[r, c] && idx < bits.Count)
                        m[r, c] = bits[idx++];
                }
            }
        }
    }

    private static void ApplyMask(int size, bool[,] m, bool[,] f, int mask)
    {
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                if (f[r, c]) continue;
                bool inv = mask switch
                {
                    0 => (r + c) % 2 == 0,
                    1 => r % 2 == 0,
                    2 => c % 3 == 0,
                    3 => (r + c) % 3 == 0,
                    4 => (r / 2 + c / 3) % 2 == 0,
                    5 => (r * c) % 2 + (r * c) % 3 == 0,
                    6 => ((r * c) % 2 + (r * c) % 3) % 2 == 0,
                    7 => ((r + c) % 2 + (r * c) % 3) % 2 == 0,
                    _ => false
                };
                if (inv) m[r, c] = !m[r, c];
            }
        }
    }

    private static void DrawFormatBits(int size, bool[,] m, int mask)
    {
        // ECC Level M = 00
        int data = (0b00 << 3) | mask;
        int rem = data;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ (((rem >> 9) & 1) * 0x537);
        int bits = ((data << 10) | rem) ^ 0x5412;

        // Bit 14 (MSB) at (8,0) & (size-1,8) -> Bit 0 (LSB) at (0,8) & (8,size-1)
        bool Bit(int idx) => ((bits >> idx) & 1) != 0;

        for (int i = 0; i <= 5; i++) m[8, i] = Bit(14 - i);
        m[8, 7] = Bit(8);
        m[8, 8] = Bit(7);
        m[7, 8] = Bit(6);
        for (int i = 0; i <= 5; i++) m[5 - i, 8] = Bit(5 - i);

        for (int i = 0; i < 7; i++) m[size - 1 - i, 8] = Bit(14 - i);
        for (int i = 0; i < 8; i++) m[8, size - 8 + i] = Bit(7 - i);
        m[size - 8, 8] = true;
    }

    private static void DrawVersionBits(int version, int size, bool[,] m)
    {
        int rem = version;
        for (int i = 0; i < 12; i++) rem = (rem << 1) ^ (((rem >> 11) & 1) * 0x1F25);
        int bits = (version << 12) | rem;
        for (int i = 0; i < 18; i++)
        {
            bool bit = ((bits >> i) & 1) != 0;
            int a = size - 11 + i % 3;
            int b = i / 3;
            m[a, b] = bit;
            m[b, a] = bit;
        }
    }

    private static int PenaltyScore(int size, bool[,] m)
    {
        int score = 0;
        // Rule 1: 5+ consecutive same-color modules in row/col
        for (int r = 0; r < size; r++)
        {
            int runR = 0, runC = 0;
            bool lastR = false, lastC = false;
            for (int c = 0; c < size; c++)
            {
                if (c == 0 || m[r, c] != lastR) { if (runR >= 5) score += 3 + (runR - 5); lastR = m[r, c]; runR = 1; }
                else runR++;
                if (c == 0 || m[c, r] != lastC) { if (runC >= 5) score += 3 + (runC - 5); lastC = m[c, r]; runC = 1; }
                else runC++;
            }
            if (runR >= 5) score += 3 + (runR - 5);
            if (runC >= 5) score += 3 + (runC - 5);
        }
        // Rule 2: 2x2 blocks
        for (int r = 0; r < size - 1; r++)
            for (int c = 0; c < size - 1; c++)
                if (m[r, c] == m[r, c + 1] && m[r, c] == m[r + 1, c] && m[r, c] == m[r + 1, c + 1]) score += 3;
        // Rule 3: finder-like patterns
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c <= size - 11; c++)
            {
                if (IsFinderLikeRow(m, r, c)) score += 40;
                if (IsFinderLikeCol(m, c, r)) score += 40;
            }
        }
        // Rule 4: dark ratio
        int dark = 0;
        for (int r = 0; r < size; r++) for (int c = 0; c < size; c++) if (m[r, c]) dark++;
        int pct = dark * 100 / (size * size);
        int k = Math.Abs(pct - 50) / 5;
        score += k * 10;
        return score;
    }

    private static bool IsFinderLikeRow(bool[,] m, int r, int c)
    {
        bool p1 = m[r, c] && !m[r, c + 1] && m[r, c + 2] && m[r, c + 3] && m[r, c + 4] && !m[r, c + 5] && m[r, c + 6] && !m[r, c + 7] && !m[r, c + 8] && !m[r, c + 9] && !m[r, c + 10];
        bool p2 = !m[r, c] && !m[r, c + 1] && !m[r, c + 2] && !m[r, c + 3] && m[r, c + 4] && !m[r, c + 5] && m[r, c + 6] && m[r, c + 7] && m[r, c + 8] && !m[r, c + 9] && m[r, c + 10];
        return p1 || p2;
    }

    private static bool IsFinderLikeCol(bool[,] m, int r, int c)
    {
        bool p1 = m[r, c] && !m[r + 1, c] && m[r + 2, c] && m[r + 3, c] && m[r + 4, c] && !m[r + 5, c] && m[r + 6, c] && !m[r + 7, c] && !m[r + 8, c] && !m[r + 9, c] && !m[r + 10, c];
        bool p2 = !m[r, c] && !m[r + 1, c] && !m[r + 2, c] && !m[r + 3, c] && m[r + 4, c] && !m[r + 5, c] && m[r + 6, c] && m[r + 7, c] && m[r + 8, c] && !m[r + 9, c] && m[r + 10, c];
        return p1 || p2;
    }
}
