# WaferScope: 웨이퍼맵 이상탐지·결함분류 모델 및 WPF 검사 프로그램

반도체 웨이퍼맵(WM-811K)에서 **정상/불량을 먼저 판정하고, 불량이면 8가지 유형 중 무엇인지 분류**하는 2단계 검사 시스템입니다.
학습한 모델을 ONNX로 변환해 **C# WPF 프로그램(exe)** 으로 구현했고, 파이썬 설치 없이 일반 PC에서 실행됩니다.

- 기간: 2026.09 ~ 2026.11 (캡스톤 디자인, 1인 프로젝트)
- 데이터: WM-811K 웨이퍼맵 (라벨이 있는 172,950장)

## 전체 흐름

```
웨이퍼맵 (0:배경 / 1:정상 die / 2:불량 die, 64x64로 리사이즈)
   │
   ▼
[1단계] 이상탐지  Deep SAD + CNN  ──► 이상 점수 > 임계값
   │ 정상                                   │ 불량
   ▼                                        ▼
 NORMAL                      [2단계] 유형 분류  CNN (8종, Softmax)
                             Center / Donut / Edge-Loc / Edge-Ring /
                             Loc / Near-full / Random / Scratch
```

- **1단계**: 정상 웨이퍼 중심으로 학습하고 소량의 불량 라벨(종류별 최대 500장)을 함께 쓰는 준지도 이상탐지(Deep SAD)입니다. 웨이퍼마다 이상 점수(정상 중심까지의 거리)를 구하고, 임계값보다 크면 불량으로 판정합니다. 임계값은 검증셋에서 `TPR - FPR`이 최대인 지점으로 한 번 정합니다.
- **2단계**: 불량으로 판정된 웨이퍼만 8가지 유형의 확률을 계산하고, 확률이 가장 높은 유형을 결과로 냅니다.

## 결과

**이상탐지 (정상/불량 판정)**

| 실험 | 주요 변경 | AUROC | 탐지율 | 오탐율 |
|---|---|---|---|---|
| Base_Model | CNN + Deep SAD | 0.9857 | 93.5% | 3.50% |
| Model2 | 불량 항 가중치 η 1 → 10 | 0.9901 | 94.2% | 3.80% |
| **Model3** | 임베딩 128 → 32 | **0.9922** | **95.7%** | 3.75% |

**불량 유형 분류 (8종, 테스트 2,081장)**

| 실험 | 주요 변경 | Train Acc | Val Acc | Val Loss | Test Acc |
|---|---|---|---|---|---|
| Base_Model | Conv 2층 단순 CNN | 91.27% | 90.13% | 0.2689 | 78.04% |
| Test1 | Conv 4층 + BatchNorm | 99.98% | 95.00% | 0.1966 | 88.42% |
| Test2 | 회전·반전 변형 + Dropout(0.3) | 95.90% | 95.90% | 0.1092 | 90.82% |
| **Test3** | 학습 Epoch 30 → 60 | 97.48% | 96.28% | 0.1203 | **91.21%** |

- 테스트셋은 이상탐지와 같은 시드(42)의 같은 웨이퍼를 사용합니다. 분류 테스트는 유형당 최대 300장씩 모은 구성입니다.
- Train Acc는 변형과 Dropout이 켜진 상태에서 측정한 값입니다.
- Test2 → Test3의 차이(약 0.4%p)는 학습을 다시 돌릴 때의 변동 범위일 수 있어서 "소폭 개선"으로 봐야 합니다.

## 폴더 구조

```
.
├─ wafer_common.py            공통 도구 (데이터 읽기, 분할, 평가·시각화)
├─ wafer_deep_sad_detect.py   1단계 이상탐지 학습 (Deep SAD)
├─ wafer_type_cnn.py          2단계 유형 분류 학습 (--stage 0~4)
├─ export_for_wpf.py          학습한 모델을 ONNX와 설정/샘플 파일로 내보내기
├─ export_wafer_json.py       프로그램에서 불러올 웨이퍼 json 만들기
├─ requirements.txt
└─ WaferInspectorWpf/         C# WPF 검사 프로그램 (.NET 8)
   ├─ *.cs, *.xaml, WaferInspector.csproj
   └─ Assets/                 detect.onnx, type.onnx, config.json, samples.json
```

## 사용 방법

### 0. 준비
```bash
pip install -r requirements.txt
```
데이터 파일 `labeled_wafer.pkl`을 저장소 루트에 둡니다. (용량 때문에 저장소에는 포함하지 않습니다. WM-811K 원본은 공개 데이터셋입니다.)

### 1. 학습 (파이썬)
```bash
# 1단계: 이상탐지 (기본값: η=10, 임베딩 32, 불량 라벨 종류별 500장)
python wafer_deep_sad_detect.py --pkl labeled_wafer.pkl --out results_d3_eta10_embed32

# 2단계: 유형 분류 (stage 4 = 최종 모델: 4층 CNN + 클래스 가중치 + 회전·반전 변형 + Dropout 0.3 + 60 epoch)
python wafer_type_cnn.py --pkl labeled_wafer.pkl --stage 4 --out results_type_s4 \
    --detect-csv results_d3_eta10_embed32/locations.csv
```

분류 모델의 단계별 비교 실험은 `--stage`로 재현합니다.

| stage | 내용 |
|---|---|
| 0 | 단순 CNN (Conv 2층, 20 epoch) |
| 1 | Conv 4층 + BatchNorm |
| 2 | + 클래스 가중치 |
| 3 | + 회전·반전 변형 + Dropout 0.3 |
| 4 | + 학습 30 → 60 epoch |

### 2. 프로그램용 파일 내보내기 (파이썬)
```bash
pip install onnx onnxruntime
python export_for_wpf.py --pkl labeled_wafer.pkl \
    --detect-ckpt results_d3_eta10_embed32/best.pt --type-ckpt results_type_s4/best.pt
```
`WaferInspectorWpf/Assets/`에 `detect.onnx`, `type.onnx`, `config.json`(임계값, 유형 이름), `samples.json`(테스트 웨이퍼 샘플)이 만들어집니다.
학습에 쓴 `--seed`(기본 42)와 같아야 샘플이 학습 데이터와 섞이지 않습니다.

### 3. 프로그램 빌드 (Windows, .NET 8 SDK)
```bash
cd WaferInspectorWpf
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```
`bin\Release\net8.0-windows\win-x64\publish\`에 `WaferInspector.exe`가 생깁니다.
**exe와 `Assets` 폴더를 같은 위치에 두면** .NET이나 파이썬 설치 없이 실행됩니다. (빌드 전에 `Assets`가 비어 있으면 모델을 못 찾습니다.)
빌드할 때 이전에 만든 exe가 실행 중이면 "다른 프로세스가 사용 중" 오류가 나므로 먼저 종료하세요.

### 4. 내 웨이퍼 불러오기 (선택)
```bash
# 불량 종류별 2장 + 정상 3장
python export_wafer_json.py --pkl labeled_wafer.pkl --out my_wafers.json

# 개수 늘리기 / 특정 유형만 / 정답 숨기기
python export_wafer_json.py --pkl labeled_wafer.pkl --out my_wafers.json --n-normal 50 --per-type 25
python export_wafer_json.py --pkl labeled_wafer.pkl --out scratch.json --label Scratch --n 10
python export_wafer_json.py --pkl labeled_wafer.pkl --out blind.json --no-label
```
프로그램의 **[파일 불러오기]** 로 json을 선택합니다. 학습에 쓰지 않은 테스트 웨이퍼만 뽑습니다.
json 형식은 `{"samples":[{"label":"Scratch","h":25,"w":27,"data":[0,1,2,...]}]}`이며, `data`는 높이×너비 개의 값(0=배경, 1=정상 die, 2=불량 die)이고 `label`은 없어도 됩니다.

## 프로그램 기능

- 웨이퍼맵 시각화 (확대·축소, die 격자, 불량 die 강조)
- 정상/불량 판정과 불량 유형별 확률 TOP 4, 처리 시간, 유형별 점검 가이드
- 샘플 일괄 검사, 자동 순환 검사 (끝나면 기록을 지우고 처음부터 반복)
- 외부 웨이퍼맵(json) 불러오기, 대기목록 초기화, 기본 샘플 다시 불러오기
- 검사 결과 CSV 저장, 웨이퍼별 검사 리포트 PNG 저장

## 한계점

- **실제 공정의 정상/불량 비율에서의 성능은 확인하지 못했습니다.** 실제 공정은 정상 웨이퍼가 압도적으로 많아서, 같은 오탐율이어도 오탐 건수가 크게 늘어납니다. 이 비율에 가까운 테스트셋으로 오탐율과 놓치는 비율을 다시 측정해야 합니다.
- **입력은 웨이퍼 카메라 사진이 아니라 die별 합격/불합격으로 만든 웨이퍼맵입니다.** 실제 현장의 장비·제품·공정에 따라 맵의 크기와 형식, 불량 모양이 다를 수 있어서, 현장 데이터 형식으로 변환하고 다시 학습·검증해야 합니다.
- 분류에서는 Scratch와 Donut이 Loc로 잘못 예측되는 경우가 많았고(혼동 행렬 분석), 이 원인에 대한 개선은 검증하지 못했습니다.

## 참고

- Ruff et al., *Deep Semi-Supervised Anomaly Detection*, ICLR 2020 ([arXiv:1906.02694](https://arxiv.org/abs/1906.02694))
- WM-811K wafer map dataset
