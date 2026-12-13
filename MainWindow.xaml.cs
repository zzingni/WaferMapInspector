using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WaferInspector;

public partial class MainWindow : Window
{
    // ------------------------------------------------------------ 표시용 사전
    private static readonly Dictionary<string, string> Kor = new()
    {
        ["Center"] = "중앙", ["Donut"] = "도넛", ["Edge-Loc"] = "가장자리 국소", ["Edge-Ring"] = "가장자리 링",
        ["Loc"] = "국소", ["Near-full"] = "거의 전면", ["Random"] = "랜덤", ["Scratch"] = "스크래치",
        ["none"] = "정상",
    };
    private static string Disp(string t) => Kor.TryGetValue(t, out var k) ? $"{t} ({k})" : t;

    private static readonly Dictionary<string, string> Advice = new()
    {
        ["Scratch"] = "긁힘(스크래치) 형태입니다. 웨이퍼 이송·핸들링 구간(로봇 암, 카세트)이나 연마(CMP) 공정의 접촉 흔적을 우선 점검하세요.",
        ["Edge-Ring"] = "가장자리를 따라 링 형태로 분포합니다. 가장자리 식각·증착 균일도와 클램프 링 상태를 점검하세요.",
        ["Edge-Loc"] = "가장자리 한쪽에 국소 불량이 있습니다. 가장자리 접촉부(클램프·핀)와 가장자리 노광·식각 편차를 점검하세요.",
        ["Center"] = "중앙에 불량이 집중되어 있습니다. 중앙부 온도·가스 분포와 스핀 코팅 중심부 공정을 점검하세요.",
        ["Donut"] = "도넛(고리) 형태입니다. 중앙과 가장자리 사이 구간의 공정 균일도(가열·식각 분포)를 점검하세요.",
        ["Loc"] = "한 구역에 국소 불량이 있습니다. 해당 위치의 파티클 오염이나 국소 공정 편차를 확인하세요.",
        ["Random"] = "불량이 전체에 무작위로 퍼져 있습니다. 클린룸 오염, 장비 파티클, 소재 문제를 점검하세요.",
        ["Near-full"] = "웨이퍼 거의 전체가 불량입니다. 해당 LOT 진행을 멈추고 전 공정 이력을 점검하세요.",
    };

    private static Brush Hex(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    private static readonly Brush Green = Hex("#22A24A"), Red = Hex("#C0392B"), Gray = Hex("#9CA3AF"),
        Amber = Hex("#E6A100"), Blue = Hex("#1F4E8C");
    private static readonly Brush[] BarColors = { Hex("#C0392B"), Hex("#E6A100"), Hex("#6B7280"), Hex("#9CA3AF") };

    // ------------------------------------------------------------ 상태
    private Inspector? _insp;
    private List<Sample> _samples = new();
    private readonly ObservableCollection<SampleRow> _rows = new();
    private readonly Dictionary<int, Result> _done = new();
    private int _idx;
    private bool _busy;
    private bool _syncing;
    private double _zoom = 1.0;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _auto = new() { Interval = TimeSpan.FromMilliseconds(1300) };
    private readonly Random _rng = new();

    public MainWindow()
    {
        InitializeComponent();
        _clock.Tick += (_, _) => ClockText.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        _clock.Start();
        _auto.Tick += async (_, _) => await AutoTick();
        Loaded += (_, _) => LoadAll();
    }

    private void LoadAll()
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "Assets");
            _insp = new Inspector(dir);
            _samples = Inspector.LoadSamples(dir);
            if (_samples.Count == 0) throw new InvalidDataException("샘플이 비어 있습니다.");
            for (int i = 0; i < _samples.Count; i++)
                _rows.Add(new SampleRow { Text = RowText(i, "대기"), Dot = Gray });
            SampleList.ItemsSource = _rows;
            ThrText.Text = $"THR  : {_insp.Config.Threshold:0.0000}";            CountText.Text = $"SAMPLES: {_samples.Count}";
            ShowSample();
        }
        catch (Exception e)
        {
            Log.Write("[로딩 오류] " + e);
            MessageBox.Show("모델/샘플 파일을 불러오지 못했습니다.\n(Assets 폴더가 exe 옆에 있어야 합니다)\n\n" + e.Message,
                "오류", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    // ------------------------------------------------------------ 그리기
    private bool ViewReady => IsLoaded && _samples.Count > 0;

    private BitmapSource Render(Sample s) => Render(s, 560, GridCheck.IsChecked == true, HiCheck.IsChecked == true);

    private static BitmapSource Render(Sample s, int maxPx, bool gridOn, bool hi)
    {
        int k = Math.Max(1, maxPx / Math.Max(s.W, s.H));          // 작은 맵은 정수배로 키워서 선명하게
        int W = s.W * k, H = s.H * k;
        bool grid = gridOn && k >= 4;
        var px = new byte[W * H * 4];
        for (int oy = 0; oy < H; oy++)
        {
            int sy = oy / k;
            for (int ox = 0; ox < W; ox++)
            {
                int v = s.Data[sy * s.W + ox / k];
                if (v == 0) continue;
                byte r, g, b;
                if (grid && (ox % k == 0 || oy % k == 0)) { r = 12; g = 18; b = 30; }
                else if (v == 2 && hi) { r = 239; g = 68; b = 68; }
                else { r = 148; g = 163; b = 184; }
                int o = (oy * W + ox) * 4;
                px[o] = b; px[o + 1] = g; px[o + 2] = r; px[o + 3] = 255;
            }
        }
        var bmp = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, px, W * 4);
        bmp.Freeze();
        return bmp;
    }

    private static (int defect, int total) DieCount(Sample s)
    {
        int d = 0, t = 0;
        foreach (var v in s.Data) { if (v > 0) t++; if (v == 2) d++; }
        return (d, t);
    }

    private void ShowSample()
    {
        if (_samples.Count == 0)          // 대기목록이 비어 있을 때의 화면
        {
            MapImage.Source = null;
            NavText.Text = "Sample #-- / --";
            OverlayText.Text = "대기목록이 비어 있습니다.\n[파일 불러오기]로 웨이퍼를 추가하세요.";
            PrevBtn.IsEnabled = false; NextBtn.IsEnabled = false;
            _syncing = true; SampleList.SelectedIndex = -1; _syncing = false;
            ClearResult();
            UpdateStats();
            return;
        }
        var s = _samples[_idx];
        Log.Write($"화면 표시: {_idx + 1}번째, 크기={s.H}x{s.W}, 데이터수={s.Data.Length}");
        NavText.Text = $"Sample #{_idx + 1:00} / {_samples.Count:00}";
        MapImage.Source = Render(s);
        CrossH.Visibility = CrossV.Visibility = CrossCheck.IsChecked == true ? Visibility.Visible : Visibility.Hidden;
        var (d, t) = DieCount(s);
        OverlayText.Text = $"SAMPLE ID : {s.Id:000} / {_samples.Count:000}\nMAP SIZE  : {s.H} x {s.W}  (-> 64 x 64)\nDIE TOTAL : {t:N0}" +
                           (s.External ? $"\nSOURCE    : {s.Name}" : "");
        PrevBtn.IsEnabled = _idx > 0;
        NextBtn.IsEnabled = _idx < _samples.Count - 1;

        _syncing = true;
        SampleList.SelectedIndex = _idx;
        SampleList.ScrollIntoView(SampleList.SelectedItem);
        _syncing = false;

        if (_done.TryGetValue(_idx, out var r)) ShowResult(s, r); else ClearResult();
        UpdateStats();
    }

    private void SetStage(Brush d1, Brush d2, string chip2)
    {
        Dot1.Fill = d1; Dot2.Fill = d2; Chip2Text.Text = chip2;
    }

    private const string Chip2Idle = "2차 결함 유형 분류  (8종 | Multi-class CNN)";

    private void ClearResult()
    {
        VerdictBox.Background = Hex("#E9E6DF");
        VerdictText.Text = "STANDBY"; VerdictText.Foreground = Hex("#64748B");
        VerdictSub.Text = "검사 전입니다"; VerdictSub.Foreground = Hex("#64748B");
        VerdictIcon.Text = "";
        ConfText.Text = LatText.Text = DieText.Text = ScoreText.Text = "-";
        ProbList.ItemsSource = null;
        AdviceText.Text = "검사 후 불량 유형에 따른 점검 가이드가 표시됩니다.";
        TruthText.Text = "-"; TruthText.Foreground = Blue;
        AlarmBox.Background = Hex("#6B7280"); AlarmText.Text = "STANDBY";
        SetStage(Gray, Gray, Chip2Idle);
        Chip1Text.Text = "1차 이상 탐지 실행  (정상 vs 불량 | Deep SAD)";
    }

    private void ShowResult(Sample s, Result r)
    {
        var (dd, dt) = DieCount(s);
        LatText.Text = $"{r.Ms:0.0} ms";
        DieText.Text = $"{dd:N0} / {dt:N0}  ({(dt > 0 ? 100.0 * dd / dt : 0):0.0}%)";
        double thr = _insp!.Config.Threshold;
        ScoreText.Text = $"{r.Score:0.000} / {thr:0.000}  ({r.Score / thr:0.00}x)";

        if (r.IsDefect && r.Probs != null)
        {
            var top = _insp.Config.Types
                .Select((t, i) => (t, p: r.Probs[i]))
                .OrderByDescending(x => x.p).Take(4).ToList();
            VerdictBox.Background = Hex("#F8D7D4");
            VerdictText.Text = "DEFECT"; VerdictText.Foreground = Red;
            VerdictSub.Text = $"불량 유형: {Disp(r.Type!)}"; VerdictSub.Foreground = Red;
            VerdictIcon.Text = "✕"; VerdictIcon.Foreground = Red;
            ConfText.Text = $"{top[0].p * 100:0.00} %";
            ProbList.ItemsSource = top.Select((x, i) => new ProbItem
            {
                Name = Disp(x.t), Percent = x.p * 100, Text = $"{x.p * 100:0.0}%", Color = BarColors[i],
            }).ToList();
            AdviceText.Text = "RECOMMENDATION: " + (Advice.TryGetValue(r.Type, out var a) ? a : "유형별 가이드가 없습니다.");
            AlarmBox.Background = Hex("#B91C1C"); AlarmText.Text = "ALARM: DEFECT DETECTED";
            Chip1Text.Text = "1차 이상 탐지 실행  →  불량 판정";
            SetStage(Green, Green, "2차 결함 유형 분류  →  " + Disp(r.Type));
        }
        else
        {
            VerdictBox.Background = Hex("#D9EFDC");
            VerdictText.Text = "NORMAL"; VerdictText.Foreground = Green;
            VerdictSub.Text = "정상 웨이퍼 (PASS)"; VerdictSub.Foreground = Green;
            VerdictIcon.Text = "O"; VerdictIcon.Foreground = Green;
            ConfText.Text = "-";
            ProbList.ItemsSource = null;
            AdviceText.Text = "정상 판정입니다. 불량이 아니므로 2차 유형 분류는 실행하지 않았습니다.";
            AlarmBox.Background = Hex("#15803D"); AlarmText.Text = "STATUS: NORMAL";
            Chip1Text.Text = "1차 이상 탐지 실행  →  정상 판정";
            SetStage(Green, Gray, "2차 결함 유형 분류  →  생략 (정상)");
        }

        if (!s.HasLabel)
        {
            TruthText.Text = "정답 정보 없음 (외부 파일)";
            TruthText.Foreground = Gray;
            return;
        }
        bool ok = IsMatch(s, r);
        TruthText.Text = $"{Disp(s.Label)}    {(ok ? "[ MATCH ]" : "[ MISMATCH ]")}";
        TruthText.Foreground = ok ? Green : Red;
    }

    private static bool IsMatch(Sample s, Result r)
    {
        bool detOk = r.IsDefect == s.IsDefect;
        bool typeOk = !s.IsDefect || (r.IsDefect && r.Type == s.Label);
        return detOk && typeOk;
    }

    private string RowText(int i, string status) => $"#{i + 1:00}{(_samples[i].External ? "* " : "  ")}{status}";

    private void UpdateStats()
    {
        int n = _done.Count;
        if (n == 0) { StatsText.Text = "검사한 장수: 0"; return; }
        var labeled = _done.Where(kv => _samples[kv.Key].HasLabel).ToList();   // 정답을 아는 웨이퍼만 정답률 계산
        int detOk = labeled.Count(kv => kv.Value.IsDefect == _samples[kv.Key].IsDefect);
        var defects = labeled.Where(kv => _samples[kv.Key].IsDefect).ToList();
        int typeOk = defects.Count(kv => kv.Value.IsDefect && kv.Value.Type == _samples[kv.Key].Label);
        double ms = _done.Values.Average(v => v.Ms);

        var sb = new StringBuilder();
        sb.AppendLine($"검사 장수           : {n} / {_samples.Count}");
        if (labeled.Count > 0)
        {
            sb.AppendLine($"정상/불량 판정 정답 : {detOk} / {labeled.Count}  ({100.0 * detOk / labeled.Count:0.0}%)");
            sb.AppendLine($"불량 {defects.Count}장 중 유형까지 정답 : {typeOk}장");
        }
        if (labeled.Count < n) sb.AppendLine($"정답 모름(외부 파일) : {n - labeled.Count}장 (정답률 계산에서 제외)");
        sb.Append($"평균 처리 시간      : {ms:0.0} ms");
        StatsText.Text = sb.ToString();
    }

    private void UpdateRow(int i, Result r)
    {
        _rows[i].Text = RowText(i, r.IsDefect ? r.Type! : "정상");
        _rows[i].Dot = r.IsDefect ? Red : Green;
    }

    // ------------------------------------------------------------ 검사
    private async Task InspectCurrentAsync()
    {
        if (_busy || _insp == null || _samples.Count == 0 || _done.ContainsKey(_idx)) return;
        _busy = true;
        InspectBtn.IsEnabled = false;
        EngineDot.Fill = Amber; EngineText.Text = "INFERENCING";
        StatusText.Text = $"STATUS: INSPECTING SAMPLE #{_idx + 1:00} ...";
        Dot1.Fill = Amber;
        int my = _idx;
        var s = _samples[my];
        try
        {
            var r = await Task.Run(() => _insp.Inspect(s));   // 화면이 멈추지 않게 백그라운드 스레드에서 실행
            _done[my] = r;
            UpdateRow(my, r);
            if (_idx == my) ShowResult(s, r);
            UpdateStats();
        }
        catch (Exception e)
        {
            Log.Write("[검사 오류] " + e);
            MessageBox.Show("검사 중 오류: " + e.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            InspectBtn.IsEnabled = true;
            EngineDot.Fill = Hex("#22C55E"); EngineText.Text = "ENGINE READY";
            StatusText.Text = "STATUS: READY [AWAITING NEXT SAMPLE]";
        }
    }

    private async Task BatchAsync()
    {
        if (_busy || _insp == null) return;
        _busy = true;
        InspectBtn.IsEnabled = false;
        EngineDot.Fill = Amber; EngineText.Text = "BATCH RUNNING";
        try
        {
            for (int i = 0; i < _samples.Count; i++)
            {
                if (_done.ContainsKey(i)) continue;
                var s = _samples[i];
                var r = await Task.Run(() => _insp.Inspect(s));
                _done[i] = r;
                UpdateRow(i, r);
                StatusText.Text = $"STATUS: BATCH INSPECTION {i + 1} / {_samples.Count}";
                UpdateStats();
            }
        }
        catch (Exception e)
        {
            Log.Write("[일괄 검사 오류] " + e);
            MessageBox.Show("일괄 검사 중 오류: " + e.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            InspectBtn.IsEnabled = true;
            EngineDot.Fill = Hex("#22C55E"); EngineText.Text = "ENGINE READY";
            StatusText.Text = "STATUS: BATCH COMPLETE";
            ShowSample();
        }
    }

    // ------------------------------------------------------------ 자동 순환
    private async Task AutoTick()
    {
        if (_busy) return;
        if (_samples.Count == 0) { StopAuto(); return; }
        if (!_done.ContainsKey(_idx)) { await InspectCurrentAsync(); return; }
        if (_idx < _samples.Count - 1) { _idx++; ShowSample(); await InspectCurrentAsync(); }
        else
        {
            // 마지막 샘플까지 끝남 -> 기록을 지우고 처음부터 다시 (중지 버튼을 누를 때까지 반복)
            ClearHistory();
            _idx = 0;
            ShowSample();
            StatusText.Text = "STATUS: AUTO CYCLE RESTART";
            await InspectCurrentAsync();
        }
    }

    private void StopAuto()
    {
        _auto.Stop();
        AutoBtn.Content = "자동 순환";
        StatusText.Text = "STATUS: READY [AUTO CYCLE STOPPED]";
    }

    // ------------------------------------------------------------ 이벤트
    private async void Inspect_Click(object sender, RoutedEventArgs e) => await InspectCurrentAsync();
    private async void Batch_Click(object sender, RoutedEventArgs e) => await BatchAsync();

    private void Move(int d)
    {
        int ni = _idx + d;
        if (ni < 0 || ni >= _samples.Count) return;
        _idx = ni;
        ShowSample();
    }
    private void Next_Click(object sender, RoutedEventArgs e) => Move(1);
    private void Prev_Click(object sender, RoutedEventArgs e) => Move(-1);

    private void Random_Click(object sender, RoutedEventArgs e)
    {
        if (_samples.Count == 0) return;
        _idx = _rng.Next(_samples.Count);
        ShowSample();
    }

    private void Auto_Click(object sender, RoutedEventArgs e)
    {
        if (_auto.IsEnabled) { StopAuto(); return; }
        if (_samples.Count == 0) { MessageBox.Show("대기목록이 비어 있습니다. 먼저 웨이퍼를 불러오세요.", "알림"); return; }
        _auto.Start();
        AutoBtn.Content = "■ 순환 중지";
        StatusText.Text = "STATUS: AUTO CYCLE RUNNING";
    }

    private void SampleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || SampleList.SelectedIndex < 0 || SampleList.SelectedIndex == _idx) return;
        _idx = SampleList.SelectedIndex;
        ShowSample();
    }

    private void View_Changed(object sender, RoutedEventArgs e)
    {
        if (!ViewReady) return;
        ShowSample();
    }

    private void SetZoom(double z)
    {
        _zoom = Math.Clamp(z, 0.5, 4.0);
        Zoom.ScaleX = Zoom.ScaleY = _zoom;
    }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.25);
    private void ZoomReset_Click(object sender, RoutedEventArgs e) => SetZoom(1.0);

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ClearHistory();
        StatusText.Text = "STATUS: HISTORY CLEARED";
        ShowSample();
    }

    // 검사 기록만 지운다 (불러온 파일 웨이퍼는 목록에 그대로 남는다). 화면 갱신은 부르는 쪽에서.
    private void ClearHistory()
    {
        _done.Clear();
        for (int i = 0; i < _rows.Count; i++) { _rows[i].Text = RowText(i, "대기"); _rows[i].Dot = Gray; }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_done.Count == 0) { MessageBox.Show("저장할 검사 결과가 없습니다. 먼저 검사를 실행하세요.", "알림"); return; }
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"wafer_inspection_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder("sample,true_label,pred_defect,pred_type,type_confidence,anomaly_score,latency_ms,source\n");
        foreach (var kv in _done.OrderBy(k => k.Key))
        {
            var s = _samples[kv.Key]; var r = kv.Value;
            double conf = r.Probs?.Max() ?? 0;
            sb.AppendLine($"{s.Id},{s.Label},{(r.IsDefect ? 1 : 0)},{r.Type ?? "none"},{conf:0.0000},{r.Score:0.0000},{r.Ms:0.0},{(s.External ? s.Name.Replace(',', '_') : "built-in")}");
        }
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));   // 엑셀에서 한글/숫자 깨짐 방지(BOM)
        StatusText.Text = "STATUS: CSV SAVED  " + dlg.FileName;
    }

    // ------------------------------------------------------------ 파일 불러오기 / 리포트 저장
    private void LoadFile_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _insp == null) return;
        if (_auto.IsEnabled) StopAuto();
        var dlg = new OpenFileDialog { Filter = "웨이퍼맵 JSON (*.json)|*.json", Title = "검사할 웨이퍼맵 파일 선택" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var add = Inspector.LoadSamplesFile(dlg.FileName);
            for (int i = 0; i < add.Count; i++) add[i].Id = i + 1;
            ReplaceSamples(add);          // 기존 대기목록과 검사 기록을 지우고, 불러온 웨이퍼로 교체
            ShowSample();
            StatusText.Text = $"STATUS: LOADED {add.Count} WAFER(S)  {Path.GetFileName(dlg.FileName)}";
            Log.Write($"파일 불러오기: {dlg.FileName} ({add.Count}장)");
        }
        catch (Exception ex)
        {
            Log.Write("[파일 불러오기 오류] " + ex);
            MessageBox.Show("웨이퍼맵 파일을 불러오지 못했습니다.\n\n" + ex.Message +
                            "\n\n(export_wafer_json.py 로 만든 json 형식이어야 합니다)",
                "오류", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // 대기목록 전체를 주어진 웨이퍼들로 바꾼다 (검사 기록도 함께 지움). 화면 갱신은 부르는 쪽에서.
    private void ReplaceSamples(List<Sample> list)
    {
        _done.Clear();
        _samples = list;
        _rows.Clear();
        for (int i = 0; i < _samples.Count; i++)
            _rows.Add(new SampleRow { Text = RowText(i, "대기"), Dot = Gray });
        CountText.Text = $"SAMPLES: {_samples.Count}";
        _idx = 0;
    }

    // 대기목록 초기화: 목록을 완전히 비운다 (검사 기록도 함께 지움).
    private void ResetList_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_auto.IsEnabled) StopAuto();
        ReplaceSamples(new List<Sample>());
        ShowSample();
        StatusText.Text = "STATUS: WAIT LIST CLEARED";
    }

    // 기본 샘플(samples.json) 불러오기: 처음 시작했을 때의 샘플로 되돌린다.
    private void RestoreSamples_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_auto.IsEnabled) StopAuto();
        try
        {
            ReplaceSamples(Inspector.LoadSamples(Path.Combine(AppContext.BaseDirectory, "Assets")));
            ShowSample();
            StatusText.Text = $"STATUS: DEFAULT SAMPLES LOADED  ({_samples.Count}장)";
        }
        catch (Exception ex)
        {
            Log.Write("[대기목록 초기화 오류] " + ex);
            MessageBox.Show("기본 샘플을 불러오지 못했습니다.\n\n" + ex.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveReport_Click(object sender, RoutedEventArgs e)
    {
        if (_insp == null || !_done.TryGetValue(_idx, out var r))
        {
            MessageBox.Show("이 웨이퍼는 아직 검사하지 않았습니다.\n먼저 [결함 검사]를 실행하세요.", "알림");
            return;
        }
        var s = _samples[_idx];
        var dlg = new SaveFileDialog
        {
            Filter = "PNG 이미지 (*.png)|*.png",
            FileName = $"wafer_report_{s.Id:000}_{DateTime.Now:yyyyMMdd_HHmmss}.png",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var (dd, dt) = DieCount(s);
            var d = new ReportData
            {
                Stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                SampleLine = $"SAMPLE #{s.Id:000}" + (s.External ? $"   ({s.Name})" : ""),
                SizeLine = $"MAP SIZE {s.H} x {s.W}  ->  {_insp.Config.ImgSize} x {_insp.Config.ImgSize}",
                Map = Render(s, 450, true, true),
                Defect = r.IsDefect,
                Verdict = r.IsDefect ? "DEFECT" : "NORMAL",
                VerdictSub = r.IsDefect ? $"불량 유형: {Disp(r.Type!)}" : "정상 웨이퍼 (PASS)",
                Confidence = r.Probs != null ? $"{r.Probs.Max() * 100:0.00} %" : "-",
                Latency = $"{r.Ms:0.0} ms",
                DieCount = $"{dd:N0} / {dt:N0}  ({(dt > 0 ? 100.0 * dd / dt : 0):0.0}%)",
                Score = $"{r.Score:0.000} / {_insp.Config.Threshold:0.000}  ({r.Score / _insp.Config.Threshold:0.00}x)",
                Advice = r.IsDefect
                    ? "RECOMMENDATION: " + (Advice.TryGetValue(r.Type!, out var a) ? a : "유형별 가이드가 없습니다.")
                    : "정상 판정입니다. 불량이 아니므로 2차 유형 분류는 실행하지 않았습니다.",
                Truth = s.HasLabel
                    ? $"TRUE LABEL: {Disp(s.Label)}    {(IsMatch(s, r) ? "[ MATCH ]" : "[ MISMATCH ]")}"
                    : "TRUE LABEL: 정답 정보 없음 (외부 파일)",
            };
            if (r.IsDefect && r.Probs != null)
                d.Top = _insp.Config.Types.Select((t, i) => (Disp(t), (double)r.Probs[i] * 100))
                             .OrderByDescending(x => x.Item2).Take(4).ToList();
            ReportBuilder.SavePng(ReportBuilder.Build(d), dlg.FileName);
            StatusText.Text = "STATUS: REPORT SAVED  " + dlg.FileName;
        }
        catch (Exception ex)
        {
            Log.Write("[리포트 저장 오류] " + ex);
            MessageBox.Show("리포트를 저장하지 못했습니다.\n\n" + ex.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void About_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show("WaferScope - 웨이퍼맵 결함 검사 시스템\n\n" +
                        "1차: Deep SAD + CNN (정상 / 불량 판정)\n" +
                        "2차: 다중분류 CNN (불량 유형 8종)\n" +
                        "데이터: WM-811K  |  실행: ONNX Runtime (CPU)\n\n" +
                        "캡스톤 디자인 시뮬레이션 프로그램",
            "프로그램 정보", MessageBoxButton.OK, MessageBoxImage.Information);

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right: e.Handled = true; Move(1); break;
            case Key.Left: e.Handled = true; Move(-1); break;
            case Key.Space:
            case Key.Enter: e.Handled = true; await InspectCurrentAsync(); break;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _auto.Stop(); _clock.Stop();
        _insp?.Dispose();
        base.OnClosed(e);
    }
}
