using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using Dalamud.Bindings.ImGui;
// Based on HHT's test renderer, for standalone ImGui snapshots only.
internal static unsafe class PreviewRenderer
{
    private static int Width, Height;
    internal static void RenderWidget(string path, int width, int height, Action draw)
    {
        Width = width; Height = height;
        var io = ImGui.GetIO(); io.DisplaySize = new(width,height);
        io.AddMousePosEvent(-100,-100); io.AddMouseButtonEvent(0,false);
        io.Fonts.Clear(); ImGui.GetStyle().AntiAliasedLinesUseTex = false;
        ushort* ranges = stackalloc ushort[] { 0x0020,0x00ff,0x2000,0x206f,0x2190,0x21ff,0x3000,0x30ff,0x31f0,0x31ff,0x4e00,0x9fff,0xff00,0xffef,0 };
        io.Fonts.AddFontFromFileTTF("C:/Windows/Fonts/msyh.ttc",18,default,ranges);
        io.Fonts.Build();
        for(var frame=0;frame<6;frame++)draw();
        SaveDraw(Path.GetFullPath(path));
    }

    private static void SaveDraw(string path)
    {
        var io = ImGui.GetIO();
        byte* atlas;
        int tw, th;
        io.Fonts.GetTexDataAsRGBA32(0, &atlas, &tw, &th);
        var pixels = new byte[Width * Height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        { pixels[i] = 11; pixels[i + 1] = 17; pixels[i + 2] = 27; pixels[i + 3] = 255; }
        var data = ImGui.GetDrawData();
        for (var n = 0; n < data.CmdListsCount; n++)
        {
            var list = new ImDrawListPtr(data.CmdLists[n]);
            for (var c = 0; c < list.CmdBuffer.Size; c++)
            {
                var cmd = list.CmdBuffer.Data[c];
                if (cmd.UserCallback != null) continue;
                for (var i = 0u; i < cmd.ElemCount; i += 3)
                {
                    var a = list.VtxBuffer.Data[list.IdxBuffer.Data[cmd.IdxOffset + i] + cmd.VtxOffset];
                    var b = list.VtxBuffer.Data[list.IdxBuffer.Data[cmd.IdxOffset + i + 1] + cmd.VtxOffset];
                    var d = list.VtxBuffer.Data[list.IdxBuffer.Data[cmd.IdxOffset + i + 2] + cmd.VtxOffset];
                    Triangle(pixels, a, b, d, cmd.ClipRect, atlas, tw, th);
                }
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SavePng(path, pixels);
        Console.WriteLine($"PREVIEW native UI: {path}");
    }

    private static void Triangle(byte[] pixels, ImDrawVert a, ImDrawVert b, ImDrawVert c, Vector4 clip, byte* tex, int tw, int th)
    {
        static float Edge(Vector2 x, Vector2 y, Vector2 p) => (p.X - x.X) * (y.Y - x.Y) - (p.Y - x.Y) * (y.X - x.X);
        var area = Edge(a.Pos, b.Pos, c.Pos);
        if (MathF.Abs(area) < .0001f) return;
        var minX = Math.Max(0, (int)MathF.Floor(MathF.Max(clip.X, MathF.Min(a.Pos.X, MathF.Min(b.Pos.X, c.Pos.X)))));
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Max(clip.Y, MathF.Min(a.Pos.Y, MathF.Min(b.Pos.Y, c.Pos.Y)))));
        var maxX = Math.Min(Width, (int)MathF.Ceiling(MathF.Min(clip.Z, MathF.Max(a.Pos.X, MathF.Max(b.Pos.X, c.Pos.X)))));
        var maxY = Math.Min(Height, (int)MathF.Ceiling(MathF.Min(clip.W, MathF.Max(a.Pos.Y, MathF.Max(b.Pos.Y, c.Pos.Y)))));
        for (var y = minY; y < maxY; y++) for (var x = minX; x < maxX; x++)
        {
            var p = new Vector2(x + .5f, y + .5f);
            var wa = Edge(b.Pos, c.Pos, p) / area;
            var wb = Edge(c.Pos, a.Pos, p) / area;
            var wc = 1 - wa - wb;
            if (wa < 0 || wb < 0 || wc < 0) continue;
            var uv = a.Uv * wa + b.Uv * wb + c.Uv * wc;
            var tx = Math.Clamp((int)(uv.X * tw), 0, tw - 1);
            var ty = Math.Clamp((int)(uv.Y * th), 0, th - 1);
            var ti = (ty * tw + tx) * 4;
            var alpha = (wa * (a.Col >> 24) + wb * (b.Col >> 24) + wc * (c.Col >> 24)) / 255f * tex[ti + 3] / 255f;
            var target = (y * Width + x) * 4;
            for (var channel = 0; channel < 3; channel++)
            {
                var shift = channel * 8;
                var color = wa * ((a.Col >> shift) & 255) + wb * ((b.Col >> shift) & 255) + wc * ((c.Col >> shift) & 255);
                color *= tex[ti + channel] / 255f;
                pixels[target + channel] = (byte)Math.Clamp(color * alpha + pixels[target + channel] * (1 - alpha), 0, 255);
            }
        }
    }

    private static void SavePng(string path, byte[] pixels)
    {
        using var file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(), Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        header[8] = 8; header[9] = 6; Chunk(file, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zip = new ZLibStream(compressed, CompressionLevel.Optimal, true))
            for (var y = 0; y < Height; y++) { zip.WriteByte(0); zip.Write(pixels, y * Width * 4, Width * 4); }
        Chunk(file, "IDAT", compressed.ToArray()); Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream file, string name, byte[] bytes)
    {
        var type = System.Text.Encoding.ASCII.GetBytes(name);
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, bytes.Length); file.Write(number); file.Write(type); file.Write(bytes);
        uint crc = uint.MaxValue;
        foreach (var value in type.Concat(bytes))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc); file.Write(number);
    }
}
