# Визуальный трекинг VMagicMirror: локальный стенд, 28.12.2026

**Обновление:** [парный прогон на штатных .bytes и C#-реплей](PAIRED.md) показал выигрыш резервного источника позы головы. В двухпоточном режиме Face + Holistic его включает флаг окружения `VMM_HOLISTIC_HEAD_RECOVERY=1`. По умолчанию он выключен. RTMW-x не дал устойчивого превосходства по углу плеча и остался только в стенде.

**Исходная гипотеза:** сохранить Face Landmarker для головы, взгляда и моргания, Hand Landmarker для 3D-пальцев. Первый кандидат на эксперимент — RTMW-x на CUDA для проверки плеч, локтей и запястий в кадре. Он не восстанавливает глубину и не заменяет 3D-трекинг рук. Стенд не меняет настройки, не открывает камеру и не перехватывает штатный ввод.

## Что именно замерено

Windows 11, Ryzen 9 9950X3D, RTX 4090, Python 3.11.9, MediaPipe 1.5.0 (CPU/XNNPACK), ONNX Runtime 1.29.0. Одна серия на граф: 15 прогревочных + 100 измерений, одна и та же публичная фотография, batch 1. Ниже — первый, отдельный от [парного сравнения](PAIRED.md) эксперимент. Время в миллисекундах, p50 / p95. [Лог прогона](results.txt), [источники каждого файла и SHA-256](fixtures.json).

| Граф и вход | CPU | CUDA EP |
|---|---:|---:|
| Face Landmarker, portrait, 478 точек + матрица | 4.26 / 4.70 | — |
| То же + 52 коэффициента лица | 4.39 / 4.95 | — |
| Hand Landmarker, right_hands, две кисти по 21 точке | 8.51 / 10.69 | — |
| Holistic, male_full_height_hands, 478 + 33 + 21 + 21 | 16.84 / 19.22 | — |
| Pose Lite, pose, 33 точки | 8.26 / 9.11 | — |
| Pose Full | 11.64 / 14.41 | — |
| Pose Heavy | 30.13 / 33.16 | — |
| SixDRepNet, готовая область головы 224² | 10.28 / 11.84 | 3.02 / 4.13 |
| Open/Closed Eye, две области 32² последовательно | 0.16 / 0.24 | 0.43 / 1.24 |
| RTMPose-m Hand, **одна** область 256² | 7.48 / 8.93 | 4.16 / 5.54 |
| RTMW-x, область человека 288×384 | 53.13 / 62.50 | 8.45 / 9.73 |

MediaPipe: синхронный VIDEO с шагом метки 33 мс, включая сборку выходных структур. Это воспроизводимый аналог, **не** измерение Unity LIVE_STREAM или отсутствующих в репозитории файлов .bytes. В последующем [сравнении](PAIRED.md) установлено: хеши графов лица и рук отличаются от файлов проверенного плеера, Holistic совпадает. На неподвижном кадре повторных детекций меньше. ONNX: только session.run и возврат тензоров на хост, включая возможные CPU-операции графа. Без поиска человека, предобработки, SimCC, сглаживания, захвата, IPC, Unity и рендера. CUDA EP проверяется явно. Ранжировать точность по этой таблице нельзя. Разброс существенен: в предыдущем прогоне Holistic дал 12.49 / 13.47, RTMW CUDA — 7.80 / 9.47.

## Почему не стоит просто менять модели

- В [контроллере](../../VMagicMirror/Assets/Baku/VMagicMirror/Scripts/MediaPipeTracker/MediaPipeTrackerTaskController.cs) выбор зависит от внешнего трекера, кистей, локтей и защиты от сбоев. [HolisticTask](../../VMagicMirror/Assets/Baku/VMagicMirror/Scripts/MediaPipeTracker/Tasks/HolisticTask.cs) намеренно отключает вывод мимики. Не подменять этим графом отдельный [Face Landmarker](https://developers.google.com/edge/mediapipe/solutions/vision/face_landmarker). Взгляд вычисляется по разности пар EyeLook, с адаптацией зеркальности. Это направление глаз аватара, не точка взгляда на мониторе.
- [SixDRepNet](https://github.com/thohemp/6DRepNet) даёт только ориентацию головы, без мимики, положения или радужек. Матрица вращения на обоих устройствах ортогональна, det ≈ 1. Тестировали граф pose_estimator из [экспорта Qualcomm](https://huggingface.co/qualcomm/SixDRepNet) без отдельного детектора. Для сильных поворотов отдельно сравнить [6DRepNet360](https://github.com/thohemp/6DRepNet360), это другой набор весов.
- [Open/Closed Eye](https://github.com/openvinotoolkit/open_model_zoo/blob/master/models/public/open-closed-eye-0001/README.md) быстрее на CPU, но бинарное состояние глаз не равно непрерывному морганию. На portrait обе пары выходов практически [0,1]; README называет это закрытыми глазами, а [официальное демо](https://github.com/openvinotoolkit/open_model_zoo/blob/master/demos/gaze_estimation_demo/cpp/src/eye_state_estimator.cpp) считает глаз открытым при `output[0] < output[1]`, что согласуется с EyeBlink около 0.23. Нужно проверить геометрию кропа и порядок меток на размеченных видео. Не инвертировать классы по одному кадру и не заменять текущую калибровку.
- [RTMPose-m / RTMW-x](https://github.com/Tau-J/rtmlib#model-zoo) дают два массива SimCC. В тесте взяты левая половина right_hands и весь male_full_height_hands с отступом; проверены размеры и конечность, не качество локализации. Не смешивать метрики [других конфигураций RTMW](https://github.com/open-mmlab/mmpose/blob/main/configs/wholebody_2d_keypoint/rtmpose/cocktail14/rtmw_cocktail14.yml) с этим экспортом cocktail13. Две последовательные кисти плюс детектор не обещают выигрыша относительно MediaPipe. Для рук важны мировые координаты, которые использует [расчёт пальцев](../../VMagicMirror/Assets/Baku/VMagicMirror/Scripts/MediaPipeTracker/MediaPipeFingerPoseCalculator.cs).
- Для 3D отдельно исследовать [GEM-X Hand Pose / Body Motion](https://github.com/NVlabs/GEM-X), [EgoHand](https://github.com/NVIDIA/IsaacCapture/tree/main/src/python/isaaccapture_egopost) и [WiLoR](https://github.com/rolpotamias/WiLoR). Первые требуют SOMA и согласования суставов; эгоцентрическая съёмка отличается от веб-камеры. У WiLoR отдельная зависимость MANO. Здесь эти модели не запускались. Ни одна не объявляется абсолютным SOTA по одному примеру.

## Опциональный адаптер и следующий тест

[simcc.rs](simcc.rs) — отдельный декодер без зависимостей и выделений в горячем цикле. Принимает два массива одного ROI и обратное аффинное преобразование, отклоняет некорректные размеры, нечисловые и слабые пики и точки за границами кадра. Выход — **2D**, не VRM-кости. В двух модульных тестах проверены смещения, нечисловые данные, границы и разные размеры осей. В отдельной проверке на сырых выходах CPU с этих же фотографий после обратной проекции при min_score=0 в кадр попали 21/21 и 133/133 точек. Это проверка формата, а не точности. Внешний процесс и Unity пока не связаны. Для пробы передавать последнюю метку кадра и исходную ориентацию изображения, сопоставлять плечи/локти/кисти COCO 5–10 с MediaPipe 11–16. Запускать параллельно только для сравнения, не открывая камеру второй раз. При пропуске/устаревании кадра сохранять штатный путь, не переиспользовать старое положение.

До включения проверить на одинаковых размеченных последовательностях с поворотами и перекрытиями: угловую ошибку головы и взгляда, F1 и задержку морганий, PCK суставов, MPJPE 3D-кистей, перестановки рук, дрожание, восстановление после потери, p95 от кадра до кости под нагрузкой рендера. Не переносить на GPU даже быстрый граф без проверки этого полного пути.

## Воспроизведение

PowerShell 7 из корня репозитория, отдельный Python 3.11 с mediapipe, numpy, opencv-python и onnxruntime-gpu (для CPU достаточно onnxruntime). Для --cuda нужны совместимые DLL CUDA и cuDNN. Скрипт не скачивает данные сам.

~~~powershell
$root = (Resolve-Path Tracking/vision).Path
$cache = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("vmm-vision-" + (New-Guid)))
$fixtures = Get-Content "$root/fixtures.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($entry in $fixtures.GetEnumerator()) {
    curl.exe --fail --location $entry.Value.url --output "$cache/$($entry.Key)"
    if ($LASTEXITCODE -ne 0) { throw $entry.Key }
}
Push-Location $cache
try {
    python "$root/benchmark.py" --cuda
    rustc --edition 2021 --test "$root/simcc.rs" -o simcc_tests.exe
    ./simcc_tests.exe
} finally { Pop-Location }
~~~

Лицензии исходного кода: [MediaPipe](https://github.com/google-ai-edge/mediapipe/blob/master/LICENSE), [MMPose](https://github.com/open-mmlab/mmpose/blob/main/LICENSE) и [проект, указанный в описании глаз](https://github.com/openvinotoolkit/open_model_zoo/blob/master/models/public/open-closed-eye-0001/model.yml) — Apache-2.0; [ONNX Runtime](https://github.com/microsoft/onnxruntime/blob/main/LICENSE) и [SixDRepNet](https://github.com/thohemp/6DRepNet/blob/master/LICENSE) — MIT. Карточка экспорта Qualcomm также отмечена MIT. Это не разрешение на перепаковку чужих весов, геометрии или тестовых фото: проверять условия каждого артефакта отдельно. В git нет моделей и снимков.
