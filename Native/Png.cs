namespace Cloth.Native;

/// <summary>
/// Minimal PNG writer for screenshots: 8-bit RGB, a zlib stream of stored (uncompressed)
/// deflate blocks, hand-rolled CRC-32 and Adler-32. Files are large but the code has no
/// dependency on System.IO.Compression.
/// </summary>
internal static class Png
{
    /// <summary>Writes tightly packed RGB rows in OpenGL order (bottom row first).</summary>
    public static void WriteRgbBottomUp(string path, ReadOnlySpan<byte> rgb, int width, int height)
    {
        int rowBytes = width * 3;
        var raw = new byte[(rowBytes + 1) * height]; // filter byte + row, top-down
        for (int y = 0; y < height; y++)
        {
            int source = (height - 1 - y) * rowBytes;
            int destination = y * (rowBytes + 1);
            raw[destination] = 0; // filter: none
            rgb.Slice(source, rowBytes).CopyTo(raw.AsSpan(destination + 1, rowBytes));
        }

        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        WriteBigEndian(header, 0, (uint)width);
        WriteBigEndian(header, 4, (uint)height);
        header[8] = 8; // bit depth
        header[9] = 2; // colour type: RGB
        WriteChunk(file, "IHDR", header);
        WriteChunk(file, "IDAT", Zlib(raw));
        WriteChunk(file, "IEND", []);
    }

    /// <summary>zlib header, stored deflate blocks of at most 65535 bytes, Adler-32 trailer.</summary>
    static byte[] Zlib(byte[] data)
    {
        const int BlockSize = 65535;
        int blocks = Math.Max(1, (data.Length + BlockSize - 1) / BlockSize);
        var output = new byte[2 + blocks * 5 + data.Length + 4];
        int o = 0;
        output[o++] = 0x78; // deflate, 32K window
        output[o++] = 0x01; // no preset dictionary, fastest level
        int position = 0;
        for (int block = 0; block < blocks; block++)
        {
            int length = Math.Min(BlockSize, data.Length - position);
            output[o++] = (byte)(block == blocks - 1 ? 1 : 0); // BFINAL; BTYPE 00 = stored
            output[o++] = (byte)length;
            output[o++] = (byte)(length >> 8);
            output[o++] = (byte)~length;
            output[o++] = (byte)(~length >> 8);
            data.AsSpan(position, length).CopyTo(output.AsSpan(o));
            o += length;
            position += length;
        }
        WriteBigEndian(output, o, Adler32(data));
        return output;
    }

    static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var header = new byte[8];
        WriteBigEndian(header, 0, (uint)data.Length);
        for (int i = 0; i < 4; i++)
            header[4 + i] = (byte)type[i];
        stream.Write(header);
        stream.Write(data);
        uint crc = Crc32(0, header.AsSpan(4, 4)); // the CRC covers the type and the data
        crc = Crc32(crc, data);
        var trailer = new byte[4];
        WriteBigEndian(trailer, 0, crc);
        stream.Write(trailer);
    }

    static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    static readonly uint[] CrcTable = BuildCrcTable();

    static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    /// <summary>Continues a CRC-32 (PNG polynomial); start with 0.</summary>
    static uint Crc32(uint crc, ReadOnlySpan<byte> data)
    {
        uint c = crc ^ 0xFFFFFFFFu;
        foreach (byte b in data)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    static uint Adler32(ReadOnlySpan<byte> data)
    {
        const uint Modulus = 65521;
        uint a = 1, b = 0;
        while (!data.IsEmpty)
        {
            int n = Math.Min(data.Length, 5552); // the largest run before b can overflow
            foreach (byte value in data[..n])
            {
                a += value;
                b += a;
            }
            a %= Modulus;
            b %= Modulus;
            data = data[n..];
        }
        return (b << 16) | a;
    }
}
