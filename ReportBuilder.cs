using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WaferInspector;

/// <summary>리포트 한 장에 들어갈 내용 (화면에 이미 계산된 문자열을 그대로 받는다)</summary>
public class ReportData
{
    public string Title { get; set; } = "WaferScope  검사 리포트";
    public string Stamp { get; set; } = "";
    public string SampleLine { get; set; } = "";
    public string SizeLine { get; set; } = "";
    public BitmapSource Map { get; set; } = null!;
    public string Verdict { get; set; } = "";       // 큰 글자 (DEFECT / NORMAL)
    public string VerdictSub { get; set; } = "";    // 그 아래 작은 줄 (불량 유형 등)
    public bool Defect { get; set; }
    public string Confidence { get; set; } = "-";
    public string Latency { get; set; } = "-";
    public string DieCount { get; set; } = "-";
    public string Score { get; set; } = "-";
    public List<(string Name, double Percent)> Top { get; set; } = new();
    public string Advice { get; set; } = "";
    public string Truth { get; set; } = "";
}

/// <summary>검사 결과 한 장을 PNG 이미지로 그린다. 화면(XAML)과 따로 그려서, 창 크기와 상관없이 항상 같은 모양이 나온다.</summary>
public static class ReportBuilder
{
    private const int W = 1100, H = 740;
    private const double Scale = 2.0;                 // 글자가 또렷하도록 2배 해상도로 저장
    private static readonly Typeface Face = new("Malgun Gothic");
    private static readonly Typeface Bold =
        new(new FontFamily("Malgun Gothic"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Mono = new("Consolas");

    private static Brush B(string hex)
    {
        var b = (Brush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    private static FormattedText T(string s, double size, Brush brush, Typeface face, double maxW = 0, double maxH = 0)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, Scale);
        if (maxW > 0) ft.MaxTextWidth = maxW;
        if (maxH > 0) ft.MaxTextHeight = maxH;
        return ft;
    }

    private static void Cell(DrawingContext g, double x, double y, double w, double h, string cap, string val, double valSize)
    {
        g.DrawRectangle(Brushes.White, new Pen(B("#7B8794"), 1), new Rect(x, y, w, h));
        g.DrawText(T(cap, 10, B("#B03A2E"), Mono), new Point(x + 8, y + 5));
        g.DrawText(T(val, valSize, B("#1F4E8C"), Bold, w - 16), new Point(x + 8, y + 22));
    }

    public static BitmapSource Build(ReportData d)
    {
        var line = new Pen(B("#7B8794"), 1);
        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.NearestNeighbor);
        using (var g = dv.RenderOpen())
        {
            g.DrawRectangle(B("#EFEBE3"), null, new Rect(0, 0, W, H));

            // ---- 머리띠
            g.DrawRectangle(B("#2B4F81"), null, new Rect(0, 0, W, 60));
            g.DrawText(T(d.Title, 22, Brushes.White, Bold), new Point(24, 14));
            var stamp = T(d.Stamp, 13, B("#DCE6F5"), Face);
            g.DrawText(stamp, new Point(W - 24 - stamp.Width, 22));

            // ---- 왼쪽: 웨이퍼맵
            var box = new Rect(24, 84, 470, 470);
            g.DrawRectangle(B("#050A12"), line, box);
            double s = Math.Min(1.0, Math.Min(450.0 / d.Map.PixelWidth, 450.0 / d.Map.PixelHeight));
            double mw = d.Map.PixelWidth * s, mh = d.Map.PixelHeight * s;
            g.DrawImage(d.Map, new Rect(box.X + (box.Width - mw) / 2, box.Y + (box.Height - mh) / 2, mw, mh));
            g.DrawText(T(d.SampleLine, 13, B("#1B1F27"), Bold, 470), new Point(24, 566));
            g.DrawText(T(d.SizeLine, 12, B("#4B5563"), Mono, 470), new Point(24, 588));
            g.DrawText(T("빨강 = 불량 die,  회색 = 정상 die,  흰색 = 웨이퍼 밖", 11, B("#6B7280"), Face, 470), new Point(24, 610));

            // ---- 오른쪽: 판정
            double x = 520, w = 556, y = 84;
            var vc = B(d.Defect ? "#C0392B" : "#22A24A");
            g.DrawRectangle(B(d.Defect ? "#F8D7D4" : "#D9EFDC"), line, new Rect(x, y, w, 116));
            g.DrawText(T("CLASSIFICATION STATUS", 10, B("#B03A2E"), Mono), new Point(x + 12, y + 6));
            g.DrawText(T(d.Verdict, 52, vc, Bold, w - 24), new Point(x + 12, y + 18));
            g.DrawText(T(d.VerdictSub, 17, vc, Bold, w - 24), new Point(x + 14, y + 86));
            y += 122;

            Cell(g, x, y, w / 2 - 3, 58, "TYPE CONFIDENCE (유형 신뢰도)", d.Confidence, 17);
            Cell(g, x + w / 2 + 3, y, w / 2 - 3, 58, "INFERENCE LATENCY (처리 시간)", d.Latency, 17);
            y += 64;
            Cell(g, x, y, w / 2 - 3, 58, "DEFECT DIE COUNT (불량 die)", d.DieCount, 14);
            Cell(g, x + w / 2 + 3, y, w / 2 - 3, 58, "ANOMALY SCORE / THRESHOLD", d.Score, 14);
            y += 70;

            if (d.Top.Count > 0)
            {
                g.DrawText(T("CNN CLASSIFICATION BREAKDOWN (TOP 4)", 12, B("#2B4F81"), Bold), new Point(x, y));
                y += 22;
                string[] colors = { "#C0392B", "#E6A100", "#6B7280", "#9CA3AF" };
                for (int i = 0; i < d.Top.Count && i < 4; i++)
                {
                    g.DrawText(T(d.Top[i].Name, 12, B("#1B1F27"), Mono), new Point(x, y));
                    var pct = T($"{d.Top[i].Percent:0.0}%", 12, B("#1B1F27"), Mono);
                    g.DrawText(pct, new Point(x + w - pct.Width, y));
                    g.DrawRectangle(Brushes.White, line, new Rect(x, y + 19, w, 10));
                    g.DrawRectangle(B(colors[i]), null, new Rect(x + 1, y + 20, Math.Max(0, (w - 2) * d.Top[i].Percent / 100.0), 8));
                    y += 36;
                }
                y += 4;
            }

            double adviceH = Math.Max(70, 640 - y);
            g.DrawRectangle(Brushes.White, line, new Rect(x, y, w, adviceH));
            g.DrawText(T(d.Advice, 12.5, B("#1B1F27"), Face, w - 20, adviceH - 12), new Point(x + 10, y + 8));

            // ---- 아래쪽
            if (!string.IsNullOrEmpty(d.Truth))
                g.DrawText(T(d.Truth, 13, B("#1B1F27"), Bold, w), new Point(x, 650));
            g.DrawText(T("※ 유형별 일반적인 참고 가이드이며, 실제 원인 판단은 공정 엔지니어 확인이 필요합니다.   |   WaferScope: Deep SAD + CNN, WM-811K, ONNX Runtime",
                10.5, B("#6B7280"), Face, W - 48), new Point(24, 706));
        }

        var bmp = new RenderTargetBitmap((int)(W * Scale), (int)(H * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    public static void SavePng(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
