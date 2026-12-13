using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Tesseract;

namespace FileManagerTool.Services
{
    public enum OcrLanguage { ChineseAndEnglish, Chinese, English }

    public sealed class OcrResult
    {
        public string Text { get; set; }
        public float Confidence { get; set; }
    }

    public sealed class OcrService
    {
        private static readonly SemaphoreSlim EngineGate = new SemaphoreSlim(1, 1);
        private readonly string _dataDirectory;

        public OcrService(string dataDirectory = null)
        {
            _dataDirectory = dataDirectory ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tessdata");
        }

        public async Task<OcrResult> RecognizeAsync(BitmapSource image, OcrLanguage language, bool sparse, CancellationToken cancellation)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if ((long)image.PixelWidth * image.PixelHeight > 40000000) throw new InvalidOperationException("图片超过 4000 万像素，请先截取需要识别的区域。");
            string languages = LanguageCode(language);
            foreach (string code in languages.Split('+'))
                if (!File.Exists(Path.Combine(_dataDirectory, code + ".traineddata")))
                    throw new InvalidOperationException("缺少 OCR 语言包 " + code + ".traineddata，请使用完整安装包修复安装。");
            var snapshot = image.IsFrozen ? image : image.Clone();
            if (!snapshot.IsFrozen) snapshot.Freeze();
            await EngineGate.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    try
                    {
                        using (var buffer = new MemoryStream())
                        {
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(snapshot)); encoder.Save(buffer);
                            using (var engine = new TesseractEngine(_dataDirectory, languages, EngineMode.LstmOnly))
                            using (var pix = Pix.LoadFromMemory(buffer.ToArray()))
                            using (var page = engine.Process(pix, sparse ? PageSegMode.SparseText : PageSegMode.Auto))
                            {
                                cancellation.ThrowIfCancellationRequested();
                                return new OcrResult { Text = ReadRows(page, cancellation), Confidence = page.GetMeanConfidence() };
                            }
                        }
                    }
                    catch (Exception exception) when (exception is DllNotFoundException || exception is BadImageFormatException || exception is TypeInitializationException)
                    {
                        throw new InvalidOperationException("OCR 引擎加载失败。请修复安装，确认 x86/x64 OCR 组件完整，并安装与程序位数一致的 Microsoft Visual C++ 2015–2019 运行库。", exception);
                    }
                    catch (TesseractException exception)
                    {
                        throw new InvalidOperationException("OCR 识别失败，请检查语言包，或截取清晰、方向正确的文字区域后重试。", exception);
                    }
                }, cancellation).ConfigureAwait(false);
            }
            finally { EngineGate.Release(); }
        }

        public static string LanguageCode(OcrLanguage language)
        {
            switch (language)
            {
                case OcrLanguage.ChineseAndEnglish: return "chi_sim+eng";
                case OcrLanguage.Chinese: return "chi_sim";
                case OcrLanguage.English: return "eng";
                default: throw new ArgumentOutOfRangeException(nameof(language));
            }
        }

        private static string ReadRows(Page page, CancellationToken cancellation)
        {
            var fragments = new List<OcrTextFragment>();
            using (var iterator = page.GetIterator())
            {
                iterator.Begin();
                do
                {
                    cancellation.ThrowIfCancellationRequested();
                    string text = iterator.GetText(PageIteratorLevel.TextLine);
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    Tesseract.Rect bounds;
                    if (!iterator.TryGetBoundingBox(PageIteratorLevel.TextLine, out bounds))
                        return page.GetText().TrimEnd('\r', '\n', '\f');
                    fragments.Add(new OcrTextFragment { Text = text, Bounds = new System.Windows.Rect(bounds.X1, bounds.Y1, bounds.Width, bounds.Height) });
                } while (iterator.Next(PageIteratorLevel.TextLine));
            }
            return OcrTextLayout.Format(fragments);
        }

        public static BitmapSource LoadImage(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                if ((long)image.PixelWidth * image.PixelHeight > 40000000) throw new InvalidOperationException("图片超过 4000 万像素，请先截取需要识别的区域。");
                image.Freeze(); return image;
            }
        }

        public static void SaveText(string path, string text) { File.WriteAllText(path, text, new UTF8Encoding(false)); }
    }
}
