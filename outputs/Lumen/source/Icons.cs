using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;

public static class Icons {
    [StructLayout(LayoutKind.Sequential)]
    struct SizeXY { public int x,y; }
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapData {
        public int type,width,height,stride;
        public ushort planes,bpp;
        public IntPtr bits;
    }
    [ComImport,Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageFactory {
        [PreserveSig] int GetImage(SizeXY size, int flags, out IntPtr bmp);
    }
    [DllImport("shell32.dll", CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bind, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IImageFactory factory);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll", EntryPoint="GetObjectW")] static extern int GetBitmap(IntPtr h, int len, out BitmapData data);

    public static ImageSource Load(string target, string iconPath, int size) {
        size=Math.Max(8, Math.Min(2048, size));
        if(!String.IsNullOrWhiteSpace(iconPath) && !String.Equals(iconPath,target,StringComparison.OrdinalIgnoreCase)) {
            ImageSource img=TryLoad(iconPath,size);
            if(img!=null) return img;
        }
        return TryLoad(target,size);
    }
    static ImageSource TryLoad(string path,int size) {
        if(String.IsNullOrWhiteSpace(path)) return null;
        IImageFactory factory=null;
        IntPtr h=IntPtr.Zero;
        try {
            path=Environment.ExpandEnvironmentVariables(path.Trim());
            int comma=path.LastIndexOf(','), index;
            if(comma>0 && Int32.TryParse(path.Substring(comma+1),out index)) {
                if(index!=0)return null; // let Shell resolve the original shortcut's icon index
                path=path.Substring(0,comma);
            }
            path=path.Trim('"');
            if(path.StartsWith(@"\\"))return null;
            if(!path.StartsWith("shell:",StringComparison.OrdinalIgnoreCase)){
                switch(Path.GetExtension(path).ToLowerInvariant()){
                    case ".jpg":case ".jpeg":case ".jfif":case ".png":case ".bmp":case ".webp":case ".tif":case ".tiff":case ".gif":case ".heic":case ".avif":
                        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete)){
                            var image=new BitmapImage();
                            image.BeginInit();
                            image.StreamSource=stream;
                            image.CacheOption=BitmapCacheOption.OnLoad;
                            image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
                            image.DecodePixelWidth=size;
                            image.EndInit();
                            image.Freeze();
                            return image;
                        }
                }
            }
            Guid iid=typeof(IImageFactory).GUID;
            if(SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out factory)<0 || factory==null) return null;
            if(factory.GetImage(new SizeXY{x=size,y=size},0x5,out h)<0 || h==IntPtr.Zero)return null;
            BitmapSource result;
            BitmapData data;
            if(GetBitmap(h,Marshal.SizeOf(typeof(BitmapData)),out data)>0 && data.bpp==32 && data.bits!=IntPtr.Zero && data.height>0) {
                int stride=data.stride, height=data.height;
                byte[] pixels=new byte[checked(stride*height)];
                for(int row=0;row<height;row++)
                    Marshal.Copy(IntPtr.Add(data.bits,(height-1-row)*stride),pixels,row*stride,stride);
                bool hasAlpha=false;
                for(int i=3;i<pixels.Length;i+=4)if(pixels[i]!=0){hasAlpha=true;break;}
                result=BitmapSource.Create(data.width,height,96,96,hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32,null,pixels,stride);
            }else result=System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(h,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            result.Freeze();
            return result;
        }catch(Exception){return null;}
        finally{
            if(h!=IntPtr.Zero)DeleteObject(h);
            if(factory!=null)Marshal.ReleaseComObject(factory);
        }
    }
}
