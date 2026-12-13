using System.ComponentModel;
using System.Windows.Media;

namespace WaferInspector;

/// <summary>시뮬레이션용 웨이퍼맵 한 장 (값: 0=배경, 1=정상 die, 2=불량 die)</summary>
public class Sample
{
    public int Id { get; set; }
    public string Label { get; set; } = "unknown"; // 실제 정답 ("none" = 정상, "unknown" = 정답 모름: 외부 파일)
    public string Name { get; set; } = "";         // 외부 파일에서 불러온 경우 이름 표시용
    public bool External { get; set; }             // true = 사용자가 파일로 불러온 웨이퍼
    public int H { get; set; }
    public int W { get; set; }
    public int[] Data { get; set; } = Array.Empty<int>();
    public bool HasLabel => !string.IsNullOrWhiteSpace(Label) && Label != "unknown";
    public bool IsDefect => HasLabel && Label != "none";
}

public class SampleFile
{
    public List<Sample> Samples { get; set; } = new();
}

public class Config
{
    public double Threshold { get; set; }          // 이 값보다 이상 점수가 크면 불량
    public string[] Types { get; set; } = Array.Empty<string>();
    public int ImgSize { get; set; } = 64;}

/// <summary>검사 결과</summary>
public record Result(double Score, bool IsDefect, string? Type, float[]? Probs, double Ms = 0);

/// <summary>왼쪽 샘플 목록의 한 줄</summary>
public class SampleRow : INotifyPropertyChanged
{
    private string _text = "";
    private Brush _dot = Brushes.Gray;
    public string Text { get => _text; set { _text = value; Raise(nameof(Text)); } }
    public Brush Dot { get => _dot; set { _dot = value; Raise(nameof(Dot)); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

/// <summary>유형별 확률 막대 한 줄</summary>
public class ProbItem
{
    public string Name { get; set; } = "";
    public double Percent { get; set; }
    public string Text { get; set; } = "";
    public Brush Color { get; set; } = Brushes.SteelBlue;
}
