using System.IO;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace WaferInspector;

/// <summary>1단계 이상탐지(정상/불량) -> 2단계 유형 분류. 파이썬 없이 ONNX 모델만으로 동작.</summary>
public sealed class Inspector : IDisposable
{
    private readonly InferenceSession _detect;
    private readonly InferenceSession _type;
    public Config Config { get; }

    public Inspector(string assetDir)
    {
        var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        Config = JsonSerializer.Deserialize<Config>(File.ReadAllText(Path.Combine(assetDir, "config.json")), opt)
                 ?? throw new InvalidDataException("config.json 을 읽지 못했습니다.");
        _detect = new InferenceSession(Path.Combine(assetDir, "detect.onnx"));
        _type = new InferenceSession(Path.Combine(assetDir, "type.onnx"));
    }

    public static List<Sample> LoadSamples(string assetDir)
    {
        var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var f = JsonSerializer.Deserialize<SampleFile>(File.ReadAllText(Path.Combine(assetDir, "samples.json")), opt);
        return f?.Samples ?? throw new InvalidDataException("samples.json 을 읽지 못했습니다.");
    }

    /// <summary>
    /// 사용자가 고른 json 파일에서 웨이퍼를 읽는다. 아래 세 가지 모양을 모두 받는다.
    ///   {"label":"Scratch", "h":25, "w":27, "data":[0,1,2,...]}      (한 장, label 은 없어도 됨)
    ///   [ {...}, {...} ]                                              (여러 장)
    ///   {"samples":[ {...}, {...} ]}                                  (samples.json 과 같은 모양)
    /// data 는 h*w 개의 값이며 0=배경, 1=정상 die, 2=불량 die.
    /// </summary>
    public static List<Sample> LoadSamplesFile(string path)
    {
        var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        var raw = root.GetRawText();
        List<Sample> list;
        if (root.ValueKind == JsonValueKind.Array)
            list = JsonSerializer.Deserialize<List<Sample>>(raw, opt) ?? new();
        else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("samples", out _))
            list = JsonSerializer.Deserialize<SampleFile>(raw, opt)?.Samples ?? new();
        else if (root.ValueKind == JsonValueKind.Object)
            list = new() { JsonSerializer.Deserialize<Sample>(raw, opt) ?? throw new InvalidDataException("웨이퍼를 읽지 못했습니다.") };
        else
            throw new InvalidDataException("지원하지 않는 json 모양입니다.");

        if (list.Count == 0) throw new InvalidDataException("파일에 웨이퍼가 없습니다.");
        string baseName = Path.GetFileNameWithoutExtension(path);
        for (int i = 0; i < list.Count; i++)
        {
            var s = list[i];
            string who = $"{i + 1}번째 웨이퍼";
            if (s.H <= 0 || s.W <= 0) throw new InvalidDataException($"{who}: h, w 가 올바르지 않습니다.");
            if (s.H > 1000 || s.W > 1000) throw new InvalidDataException($"{who}: 크기가 너무 큽니다 ({s.H}x{s.W}).");
            if (s.Data.Length != s.H * s.W)
                throw new InvalidDataException($"{who}: data 개수({s.Data.Length})가 h*w({s.H * s.W})와 다릅니다.");
            if (s.Data.Any(v => v < 0 || v > 2))
                throw new InvalidDataException($"{who}: data 값은 0, 1, 2 만 가능합니다.");
            if (string.IsNullOrWhiteSpace(s.Label)) s.Label = "unknown";
            s.External = true;
            s.Name = list.Count == 1 ? baseName : $"{baseName}-{i + 1}";
        }
        return list;
    }

    /// <summary>원본 웨이퍼맵 -> 64x64 (nearest). 학습 때 쓴 전처리와 같은 방식.</summary>
    public float[] Resize(Sample s)
    {
        int n = Config.ImgSize;
        var o = new float[n * n];
        for (int y = 0; y < n; y++)
        {
            int sy = Math.Min(s.H - 1, (int)Math.Floor(y * (double)s.H / n));
            for (int x = 0; x < n; x++)
            {
                int sx = Math.Min(s.W - 1, (int)Math.Floor(x * (double)s.W / n));
                o[y * n + x] = s.Data[sy * s.W + sx];
            }
        }
        return o;
    }

    public Result Inspect(Sample s)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = InspectCore(s);
        return r with { Ms = sw.Elapsed.TotalMilliseconds };
    }

    private Result InspectCore(Sample s)
    {
        int n = Config.ImgSize;
        Log.Write($"검사 시작: 샘플 {s.Id} 라벨={s.Label} 크기={s.H}x{s.W} 데이터수={s.Data.Length}");
        var tensor = new DenseTensor<float>(Resize(s), new[] { 1, 1, n, n });
        var inputs = new[] { NamedOnnxValue.CreateFromTensor("input", tensor) };

        double score;
        using (var r = _detect.Run(inputs))
            score = r.First().AsEnumerable<float>().First();

        Log.Write($"  이상탐지 완료: 점수={score:0.0000}, 기준값={Config.Threshold:0.0000}");
        if (score <= Config.Threshold)
            return new Result(score, false, null, null);   // 정상 -> 유형 분류는 하지 않음

        float[] probs;
        using (var r = _type.Run(inputs))
            probs = r.First().AsEnumerable<float>().ToArray();
        Log.Write($"  유형분류 완료: 확률 {probs.Length}개 (유형 이름 {Config.Types.Length}개)");
        int best = Array.IndexOf(probs, probs.Max());
        return new Result(score, true, Config.Types[best], probs);
    }

    public void Dispose()
    {
        _detect.Dispose();
        _type.Dispose();
    }
}
