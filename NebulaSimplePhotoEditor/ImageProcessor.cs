using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NebulaSimplePhotoEditor
{
    /// <summary>
    /// Görüntü yükleme, kaydetme ve düzenleme işlemleri.
    /// Tüm sonuçlar 96 DPI, Bgra32 biçiminde ve dondurulmuş (Freeze) olarak döner;
    /// böylece arka plan iş parçacıklarında güvenle kullanılabilir.
    /// </summary>
    internal static class ImageProcessor
    {
        public static readonly string[] SupportedExtensions =
            { ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".webp" };

        public static bool IsSupported(string path) =>
            SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        #region Yükleme / Kaydetme

        public static BitmapSource Load(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];
            return ToBgra32(ApplyExifOrientation(frame, ReadExifOrientation(frame)));
        }

        public static void Save(BitmapSource source, string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            BitmapEncoder encoder;
            BitmapSource toEncode = source;
            switch (ext)
            {
                case ".jpg":
                case ".jpeg":
                case ".jfif":
                    encoder = new JpegBitmapEncoder { QualityLevel = 92 };
                    toEncode = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
                    break;
                case ".bmp":
                    encoder = new BmpBitmapEncoder();
                    toEncode = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
                    break;
                case ".tif":
                case ".tiff":
                    encoder = new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw };
                    break;
                case ".gif":
                    encoder = new GifBitmapEncoder();
                    break;
                default:
                    encoder = new PngBitmapEncoder();
                    break;
            }

            encoder.Frames.Add(BitmapFrame.Create(toEncode));

            // Önce belleğe yaz, sonra dosyaya; hata olursa mevcut dosya bozulmaz.
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            File.WriteAllBytes(path, buffer.ToArray());
        }

        private static int ReadExifOrientation(BitmapSource frame)
        {
            try
            {
                if (frame.Metadata is BitmapMetadata metadata &&
                    metadata.ContainsQuery("System.Photo.Orientation") &&
                    metadata.GetQuery("System.Photo.Orientation") is ushort orientation)
                {
                    return orientation;
                }
            }
            catch
            {
                // Bazı biçimler bu sorguyu desteklemiyor; yönlendirme yok sayılır.
            }
            return 1;
        }

        private static BitmapSource ApplyExifOrientation(BitmapSource source, int orientation)
        {
            Transform? transform = orientation switch
            {
                2 => new ScaleTransform(-1, 1),
                3 => new RotateTransform(180),
                4 => new ScaleTransform(1, -1),
                5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
                6 => new RotateTransform(90),
                7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
                8 => new RotateTransform(270),
                _ => null
            };
            return transform == null ? source : new TransformedBitmap(source, transform);
        }

        #endregion

        #region Piksel yardımcıları

        public static BitmapSource ToBgra32(BitmapSource source)
        {
            BitmapSource converted = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = converted.PixelWidth, h = converted.PixelHeight;
            var pixels = new byte[w * h * 4];
            converted.CopyPixels(pixels, w * 4, 0);
            return Create(pixels, w, h);
        }

        private static BitmapSource Create(byte[] pixels, int width, int height)
        {
            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            bmp.Freeze();
            return bmp;
        }

        private static byte[] GetPixels(BitmapSource source, out int width, out int height)
        {
            BitmapSource bgra = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            width = bgra.PixelWidth;
            height = bgra.PixelHeight;
            var pixels = new byte[width * height * 4];
            bgra.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }

        private static byte ClampByte(double v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5);

        #endregion

        #region Geometrik işlemler

        public static BitmapSource Crop(BitmapSource source, Int32Rect rect) =>
            ToBgra32(new CroppedBitmap(source, rect));

        public static BitmapSource Rotate(BitmapSource source, double angle) =>
            ToBgra32(new TransformedBitmap(source, new RotateTransform(angle)));

        public static BitmapSource FlipHorizontal(BitmapSource source) =>
            ToBgra32(new TransformedBitmap(source, new ScaleTransform(-1, 1)));

        /// <summary>
        /// Bikübik (Catmull-Rom) ayrıştırılabilir yeniden örnekleme. Küçültmede filtre
        /// genişletilerek kenar yumuşatma (antialias) yapılır.
        /// </summary>
        public static BitmapSource Resize(BitmapSource source, int newWidth, int newHeight)
        {
            byte[] src = GetPixels(source, out int w, out int h);
            if (w == newWidth && h == newHeight)
                return Create(src, w, h);

            // Yatay geçiş: w x h -> newWidth x h
            var horizontal = ComputeWeights(w, newWidth);
            var temp = new byte[newWidth * h * 4];
            Parallel.For(0, h, y =>
            {
                int srcRow = y * w * 4, dstRow = y * newWidth * 4;
                for (int x = 0; x < newWidth; x++)
                {
                    int start = horizontal.Start[x], count = horizontal.Count[x], wOff = x * horizontal.Stride;
                    double b = 0, g = 0, r = 0, a = 0;
                    for (int k = 0; k < count; k++)
                    {
                        double weight = horizontal.Weights[wOff + k];
                        int p = srcRow + (start + k) * 4;
                        b += src[p] * weight; g += src[p + 1] * weight; r += src[p + 2] * weight; a += src[p + 3] * weight;
                    }
                    int d = dstRow + x * 4;
                    temp[d] = ClampByte(b); temp[d + 1] = ClampByte(g); temp[d + 2] = ClampByte(r); temp[d + 3] = ClampByte(a);
                }
            });

            // Dikey geçiş: newWidth x h -> newWidth x newHeight
            var vertical = ComputeWeights(h, newHeight);
            var dst = new byte[newWidth * newHeight * 4];
            int rowBytes = newWidth * 4;
            Parallel.For(0, newHeight, y =>
            {
                int start = vertical.Start[y], count = vertical.Count[y], wOff = y * vertical.Stride;
                int dstRow = y * rowBytes;
                var acc = new double[rowBytes];
                for (int k = 0; k < count; k++)
                {
                    double weight = vertical.Weights[wOff + k];
                    int srcRow = (start + k) * rowBytes;
                    for (int i = 0; i < rowBytes; i++)
                        acc[i] += temp[srcRow + i] * weight;
                }
                for (int i = 0; i < rowBytes; i++)
                    dst[dstRow + i] = ClampByte(acc[i]);
            });

            return Create(dst, newWidth, newHeight);
        }

        private sealed record ResampleWeights(int[] Start, int[] Count, double[] Weights, int Stride);

        private static ResampleWeights ComputeWeights(int srcSize, int dstSize)
        {
            double scale = (double)srcSize / dstSize;
            double filterScale = Math.Max(1.0, scale);
            double support = 2.0 * filterScale;
            int stride = (int)Math.Ceiling(support) * 2 + 2;

            var start = new int[dstSize];
            var count = new int[dstSize];
            var weights = new double[dstSize * stride];

            for (int i = 0; i < dstSize; i++)
            {
                double center = (i + 0.5) * scale;
                int min = Math.Max(0, (int)Math.Floor(center - support));
                int max = Math.Min(srcSize, (int)Math.Ceiling(center + support));
                max = Math.Min(max, min + stride);

                double sum = 0;
                for (int x = min; x < max; x++)
                {
                    double weight = Cubic((x + 0.5 - center) / filterScale);
                    weights[i * stride + (x - min)] = weight;
                    sum += weight;
                }
                if (sum != 0)
                {
                    for (int x = min; x < max; x++)
                        weights[i * stride + (x - min)] /= sum;
                }
                start[i] = min;
                count[i] = max - min;
            }
            return new ResampleWeights(start, count, weights, stride);
        }

        private static double Cubic(double x)
        {
            const double a = -0.5;
            x = Math.Abs(x);
            if (x < 1) return ((a + 2) * x - (a + 3)) * x * x + 1;
            if (x < 2) return (((x - 5) * x + 8) * x - 4) * a;
            return 0;
        }

        #endregion

        #region Belge rengini geliştir

        /// <summary>
        /// Taranmış / fotoğrafı çekilmiş belgeleri temizler:
        /// 1) Kağıdın aydınlatmasını (gölge, sarımsı ton, vinyet) tahmin eder,
        /// 2) Her pikseli bu arka plana bölerek kağıdı düzgün beyaza çeker,
        /// 3) Siyah/beyaz noktaları ayarlayıp yazıyı koyulaştırır, renkleri (mühür, vurgu) canlandırır.
        /// </summary>
        public static BitmapSource EnhanceDocument(BitmapSource source)
        {
            byte[] px = GetPixels(source, out int w, out int h);

            // --- 1. Arka plan (kağıt) tahmini: küçült -> maksimum filtre (yazıyı sil) -> bulanıklaştır
            int scale = Math.Max(1, (int)Math.Ceiling(Math.Max(w, h) / 400.0));
            int sw = (w + scale - 1) / scale, sh = (h + scale - 1) / scale;
            var background = new float[3][];
            for (int c = 0; c < 3; c++) background[c] = new float[sw * sh];

            Parallel.For(0, sh, sy =>
            {
                int y0 = sy * scale, y1 = Math.Min(h, y0 + scale);
                for (int sx = 0; sx < sw; sx++)
                {
                    int x0 = sx * scale, x1 = Math.Min(w, x0 + scale);
                    double b = 0, g = 0, r = 0; int n = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        int p = (y * w + x0) * 4;
                        for (int x = x0; x < x1; x++, p += 4)
                        {
                            b += px[p]; g += px[p + 1]; r += px[p + 2]; n++;
                        }
                    }
                    int i = sy * sw + sx;
                    background[0][i] = (float)(b / n);
                    background[1][i] = (float)(g / n);
                    background[2][i] = (float)(r / n);
                }
            });

            // Renkli mürekkebin (mavi kalem, mühür) arka planı boyamaması için kanallar ayrı ayrı değil,
            // pencere içindeki en parlak (kağıt) pikselin rengi birlikte alınır.
            background = MaxFilterByLuminance(background, sw, sh, 5);
            Parallel.For(0, 3, c =>
            {
                float[] plane = BoxBlur(background[c], sw, sh, 6);
                plane = BoxBlur(plane, sw, sh, 6);
                background[c] = plane;
            });

            // Her tam çözünürlük satırı/sütunu için çift doğrusal örnekleme indeksleri
            var xi0 = new int[w]; var xi1 = new int[w]; var xf = new float[w];
            for (int x = 0; x < w; x++) Bilinear(x, scale, sw, out xi0[x], out xi1[x], out xf[x]);
            var yi0 = new int[h]; var yi1 = new int[h]; var yf = new float[h];
            for (int y = 0; y < h; y++) Bilinear(y, scale, sh, out yi0[y], out yi1[y], out yf[y]);

            float SampleBackground(int c, int x, int y)
            {
                float[] p = background[c];
                int r0 = yi0[y] * sw, r1 = yi1[y] * sw;
                float top = p[r0 + xi0[x]] + (p[r0 + xi1[x]] - p[r0 + xi0[x]]) * xf[x];
                float bottom = p[r1 + xi0[x]] + (p[r1 + xi1[x]] - p[r1 + xi0[x]]) * xf[x];
                return Math.Max(1f, top + (bottom - top) * yf[y]);
            }

            // --- 2. Siyah noktayı bulmak için normalize edilmiş parlaklık histogramı (örneklemeli)
            const int Bins = 1024;
            var histogram = new long[Bins];
            int step = Math.Max(1, (int)Math.Sqrt((double)w * h / 400_000));
            long samples = 0;
            for (int y = 0; y < h; y += step)
            {
                for (int x = 0; x < w; x += step)
                {
                    int p = (y * w + x) * 4;
                    double lum = 0.114 * Math.Min(1, px[p] / SampleBackground(0, x, y))
                               + 0.587 * Math.Min(1, px[p + 1] / SampleBackground(1, x, y))
                               + 0.299 * Math.Min(1, px[p + 2] / SampleBackground(2, x, y));
                    histogram[Math.Min(Bins - 1, (int)(lum * (Bins - 1)))]++;
                    samples++;
                }
            }

            double blackPoint = 0;
            long cumulative = 0, target = (long)(samples * 0.01);
            for (int i = 0; i < Bins; i++)
            {
                cumulative += histogram[i];
                if (cumulative >= target) { blackPoint = (double)i / (Bins - 1); break; }
            }
            blackPoint = Math.Clamp(blackPoint, 0.0, 0.55);
            const double WhitePoint = 0.90; // kağıt dokusunu/gürültüsünü beyaza çeker
            const double Gamma = 1.35;      // ara tonları (yazıyı) koyulaştırır
            const double Saturation = 1.25;

            // Oran -> çıkış değeri için arama tablosu
            var lut = new float[Bins];
            for (int i = 0; i < Bins; i++)
            {
                double ratio = (double)i / (Bins - 1);
                double t = Math.Clamp((ratio - blackPoint) / (WhitePoint - blackPoint), 0, 1);
                lut[i] = (float)(Math.Pow(t, Gamma) * 255.0);
            }

            // --- 3. Çıkış
            var output = new byte[px.Length];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int p = (y * w + x) * 4;
                    float b = lut[Math.Min(Bins - 1, (int)(px[p] / SampleBackground(0, x, y) * (Bins - 1)))];
                    float g = lut[Math.Min(Bins - 1, (int)(px[p + 1] / SampleBackground(1, x, y) * (Bins - 1)))];
                    float r = lut[Math.Min(Bins - 1, (int)(px[p + 2] / SampleBackground(2, x, y) * (Bins - 1)))];

                    float gray = 0.114f * b + 0.587f * g + 0.299f * r;
                    output[p] = ClampByte(gray + (b - gray) * Saturation);
                    output[p + 1] = ClampByte(gray + (g - gray) * Saturation);
                    output[p + 2] = ClampByte(gray + (r - gray) * Saturation);
                    output[p + 3] = px[p + 3];
                }
            });

            return Create(output, w, h);
        }

        private static void Bilinear(int i, int scale, int size, out int i0, out int i1, out float frac)
        {
            double f = Math.Clamp((i + 0.5) / scale - 0.5, 0, size - 1);
            i0 = (int)f;
            i1 = Math.Min(i0 + 1, size - 1);
            frac = (float)(f - i0);
        }

        /// <summary>
        /// Ayrıştırılabilir "en parlak komşu" filtresi: her pencerede parlaklığı en yüksek
        /// pikselin B, G, R değerlerini birlikte seçer (renk tonu korunur, yazı silinir).
        /// </summary>
        private static float[][] MaxFilterByLuminance(float[][] src, int w, int h, int radius)
        {
            static float Lum(float[][] p, int i) => 0.114f * p[0][i] + 0.587f * p[1][i] + 0.299f * p[2][i];

            float[][] Pass(float[][] input, bool horizontal)
            {
                var output = new float[3][];
                for (int c = 0; c < 3; c++) output[c] = new float[w * h];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int a = horizontal ? Math.Max(0, x - radius) : Math.Max(0, y - radius);
                        int b = horizontal ? Math.Min(w - 1, x + radius) : Math.Min(h - 1, y + radius);
                        int best = y * w + x;
                        float bestLum = -1;
                        for (int k = a; k <= b; k++)
                        {
                            int i = horizontal ? y * w + k : k * w + x;
                            float l = Lum(input, i);
                            if (l > bestLum) { bestLum = l; best = i; }
                        }
                        int o = y * w + x;
                        output[0][o] = input[0][best];
                        output[1][o] = input[1][best];
                        output[2][o] = input[2][best];
                    }
                }
                return output;
            }

            return Pass(Pass(src, horizontal: true), horizontal: false);
        }

        private static float[] BoxBlur(float[] src, int w, int h, int radius)
        {
            var tmp = new float[src.Length];
            var dst = new float[src.Length];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float sum = 0; int n = 0;
                    for (int k = Math.Max(0, x - radius); k <= Math.Min(w - 1, x + radius); k++) { sum += src[y * w + k]; n++; }
                    tmp[y * w + x] = sum / n;
                }
            }
            for (int y = 0; y < h; y++)
            {
                int a = Math.Max(0, y - radius), b = Math.Min(h - 1, y + radius);
                for (int x = 0; x < w; x++)
                {
                    float sum = 0;
                    for (int k = a; k <= b; k++) sum += tmp[k * w + x];
                    dst[y * w + x] = sum / (b - a + 1);
                }
            }
            return dst;
        }

        #endregion
    }
}
