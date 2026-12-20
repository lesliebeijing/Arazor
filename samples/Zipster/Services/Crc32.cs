namespace Zipster;

/// <summary>Standard CRC-32 (reflected polynomial 0xEDB88320) used by ZIP and gzip.</summary>
public static class Crc32
{
    public const uint Initial = 0xFFFFFFFFu;

    private static readonly uint[] Table = CreateTable();

    public static uint Update(uint state, ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
            state = Table[(state ^ value) & 0xFF] ^ (state >> 8);
        return state;
    }

    public static uint Complete(uint state) => ~state;

    public static uint Compute(ReadOnlySpan<byte> data) => Complete(Update(Initial, data));

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            table[i] = value;
        }
        return table;
    }
}
