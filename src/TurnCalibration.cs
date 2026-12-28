using System.IO.Compression;
internal static class TurnCalibration {
    internal static readonly byte[] Field=Load();
    static byte[] Load(){
        using var src=typeof(TurnCalibration).Assembly.GetManifestResourceStream("CatCursor.Turns")!;
        using var decoder=new BrotliStream(src,CompressionMode.Decompress);
        byte[] field=new byte[64*37*37*2];
        decoder.ReadExactly(field);
        return field;
    }
}
