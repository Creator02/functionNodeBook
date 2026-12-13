using System;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace FileManagerTool.Services
{
    public static class ScreenCaptureService
    {
        public static BitmapSource CapturePrimaryScreen()
        {
            var bounds = Forms.Screen.PrimaryScreen.Bounds;
            using (var bitmap = new Bitmap(bounds.Width, bounds.Height))
            {
                using (var graphics = Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                    stream.Position = 0;
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
        }

        public static Int32Rect GetPixelBounds(Rect selection, System.Windows.Size displaySize, int pixelWidth, int pixelHeight)
        {
            if (displaySize.Width <= 0 || displaySize.Height <= 0 || selection.IsEmpty) return Int32Rect.Empty;
            double scaleX = pixelWidth / displaySize.Width, scaleY = pixelHeight / displaySize.Height;
            int left = (int)Math.Floor(Math.Max(0, Math.Min(pixelWidth, selection.Left * scaleX)));
            int top = (int)Math.Floor(Math.Max(0, Math.Min(pixelHeight, selection.Top * scaleY)));
            int right = (int)Math.Ceiling(Math.Max(left, Math.Min(pixelWidth, selection.Right * scaleX)));
            int bottom = (int)Math.Ceiling(Math.Max(top, Math.Min(pixelHeight, selection.Bottom * scaleY)));
            return right - left < 2 || bottom - top < 2 ? Int32Rect.Empty : new Int32Rect(left, top, right - left, bottom - top);
        }

        public static string SaveImage(BitmapSource image, string folder)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) encoder.Save(stream);
            return path;
        }

        public static void SaveImageToFile(BitmapSource image, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            // Encode before opening the destination so encoding failures preserve an existing file.
            using (var buffer = new MemoryStream())
            {
                encoder.Save(buffer);
                File.WriteAllBytes(path, buffer.ToArray());
            }
        }

        public static string ImageReference(string notePath, string imagePath, bool markdown)
        {
            var folder = new Uri(Path.GetDirectoryName(Path.GetFullPath(notePath)) + Path.DirectorySeparatorChar);
            string relative = folder.MakeRelativeUri(new Uri(Path.GetFullPath(imagePath)))
                .GetComponents(UriComponents.SerializationInfoString, UriFormat.UriEscaped);
            return markdown ? "![截图](<" + relative + ">)" : imagePath;
        }
    }
}
