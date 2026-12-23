// Compile with desktop/Brand.cs and the desktop WPF references.
using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class MakeIcon
{
    [STAThread]
    static void Main(string[] args)
    {
        int[] sizes = {16,20,24,28,32,40,48,64,96,128,256};
        using (var output = new BinaryWriter(File.Create(args[0])))
        {
            output.Write((ushort)0);
            output.Write((ushort)1);
            output.Write((ushort)sizes.Length);
            output.BaseStream.Position = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int n = sizes[i], offset = (int)output.BaseStream.Position;
                var image = Brand.IconImage(n);
                if (n == 256)
                {
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using (var stream = new MemoryStream()) {
                        png.Save(stream);
                        output.Write(stream.ToArray());
                    }
                }
                else
                {
                    var pixels = new byte[n*n*4];
                    new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels,n*4,0);
                    int maskStride = ((n+31)/32)*4;
                    var mask = new byte[maskStride*n];
                    output.Write(40); output.Write(n); output.Write(2*n);
                    output.Write((ushort)1); output.Write((ushort)32);
                    output.Write(new byte[24]);
                    for (int y=0; y<n; y++) {
                        int row = (n-1-y)*n*4;
                        output.Write(pixels,row,n*4);
                        for (int x=0; x<n; x++)
                            if (pixels[row+x*4+3]==0) mask[y*maskStride+x/8] |= (byte)(128>>(x%8));
                    }
                    output.Write(mask);
                }
                int end = (int)output.BaseStream.Position;
                output.BaseStream.Position = 6 + 16*i;
                output.Write((byte)n); output.Write((byte)n); output.Write((ushort)0);
                output.Write((ushort)1); output.Write((ushort)32);
                output.Write(end-offset); output.Write(offset);
                output.BaseStream.Position=end;
            }
        }
    }
}
