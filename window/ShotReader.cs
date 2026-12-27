using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using ZXing;

internal static class ShotReader
{
    internal static async Task<string> Read(Bitmap image, string kind)
    {
        if (kind == "qr")
        {
            var reader = new BarcodeReader { AutoRotate = true };
            reader.Options.PossibleFormats = new[] { BarcodeFormat.QR_CODE };
            reader.Options.TryInverted = reader.Options.TryHarder = true;
            var result = reader.Decode(image);
            return result == null ? null : result.Text;
        }
        var ocr = WinType("Windows.Media.Ocr.OcrEngine");
        var engine = ocr.GetMethod("TryCreateFromUserProfileLanguages").Invoke(null, null);
        if (engine == null) throw new NotSupportedException("当前系统没有可用的 OCR 语言包。");
        int limit = Convert.ToInt32(ocr.GetProperty("MaxImageDimension").GetValue(null));
        using (var bitmap = ToSoftwareBitmap(image, limit))
        {
            var run = ocr.GetMethod("RecognizeAsync");
            var operation = run.Invoke(engine, new object[] { bitmap });
            var asTask = RuntimeType("System.WindowsRuntimeSystemExtensions").GetMethods()
                .First(m => m.Name == "AsTask" && m.IsGenericMethod && m.GetGenericArguments().Length == 1
                    && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name.StartsWith("IAsyncOperation"));
            var task = (Task)asTask.MakeGenericMethod(run.ReturnType.GetGenericArguments()).Invoke(null, new[] { operation });
            await task;
            return Text(task.GetType().GetProperty("Result").GetValue(task), kind == "table");
        }
    }

    private static Type WinType(string name)
    {
        return Type.GetType(name + ", " + name.Substring(0, name.LastIndexOf('.')) + ", ContentType=WindowsRuntime");
    }

    private static Type RuntimeType(string name)
    {
        return Type.GetType(name + ", System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
    }

    // 截图直接交给本机 WinRT 引擎，不创建图片文件。
    private static IDisposable ToSoftwareBitmap(Bitmap image, int limit)
    {
        int longest = Math.Max(image.Width, image.Height);
        double scale = Math.Min(longest < 1200 ? 2 : 1, (double)limit / longest);
        int width = Math.Max(1, (int)(image.Width * scale)), height = Math.Max(1, (int)(image.Height * scale));
        var pixels = new byte[4 * width * height];
        using (var bitmap = new Bitmap(image, width, height))
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
            finally { bitmap.UnlockBits(data); }
        }
        var buffer = RuntimeType("System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions")
            .GetMethod("AsBuffer", new[] { typeof(byte[]) }).Invoke(null, new object[] { pixels });
        var create = WinType("Windows.Graphics.Imaging.SoftwareBitmap").GetMethods()
            .First(m => m.Name == "CreateCopyFromBuffer" && m.GetParameters().Length == 5);
        return (IDisposable)create.Invoke(null, new object[] { buffer,
            Enum.Parse(WinType("Windows.Graphics.Imaging.BitmapPixelFormat"), "Bgra8"), width, height,
            Enum.Parse(WinType("Windows.Graphics.Imaging.BitmapAlphaMode"), "Ignore") });
    }

    private sealed class Word
    {
        public string text;
        public double left, right, middle, height;
    }

    private static string Text(dynamic result, bool table)
    {
        var lines = new List<string>();
        var words = new List<Word>();
        foreach (dynamic line in result.Lines)
        {
            var row = new List<Word>();
            foreach (dynamic word in line.Words)
            {
                var box = word.BoundingRect;
                row.Add(new Word { text = word.Text, left = box.X, right = box.X + box.Width,
                    middle = box.Y + box.Height / 2, height = box.Height });
            }
            if (table) words.AddRange(row);
            else lines.Add(Join(row));
        }
        if (!table || words.Count == 0) return String.Join(Environment.NewLine, lines);

        // 同一行的单元格常被系统拆成多行。用字框中线对齐，再根据横向空白划分列。
        double height = words.Select(w => w.height).OrderBy(v => v).ElementAt(words.Count / 2);
        var rows = new List<List<Word>>();
        foreach (var word in words.OrderBy(w => w.middle))
        {
            if (rows.Count == 0 || word.middle - rows.Last()[0].middle > height * .65) rows.Add(new List<Word>());
            rows.Last().Add(word);
        }
        var dividers = new List<double>();
        double edge = words.Min(w => w.left);
        foreach (var word in words.OrderBy(w => w.left))
        {
            if (word.left - edge > height * .95) dividers.Add((edge + word.left) / 2);
            edge = Math.Max(edge, word.right);
        }
        foreach (var row in rows)
        {
            var cells = new List<string>();
            var cell = new List<Word>();
            foreach (var word in row.OrderBy(w => w.left))
            {
                while (cells.Count < dividers.Count && word.left > dividers[cells.Count])
                {
                    cells.Add(Join(cell));
                    cell.Clear();
                }
                cell.Add(word);
            }
            cells.Add(Join(cell));
            lines.Add(String.Join("\t", cells));
        }
        return String.Join(Environment.NewLine, lines);
    }

    private static string Join(List<Word> words)
    {
        var line = new StringBuilder();
        Word previous = null;
        foreach (var word in words)
        {
            if (previous != null && word.left - previous.right > word.height * .22) line.Append(' ');
            line.Append(word.text);
            previous = word;
        }
        return line.ToString();
    }
}
