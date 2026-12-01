# Fremde Bestandteile

Diese Version baut auf Arbeit anderer auf. Alle Bestandteile stehen unter Lizenzen, die das Weitergeben erlauben.

| Bestandteil | Wofür | Lizenz |
| --- | --- | --- |
| [Holm](https://github.com/ademerci/Holm) von ademerci | die ganze Grundlage der App | MIT, Copyright (c) 2026 ademerci (siehe [LICENSE](LICENSE)) |
| [YOLOX](https://github.com/Megvii-BaseDetection/YOLOX) (Modelle YOLOX-Tiny und YOLOX-S) von Megvii Inc. | Personen im Kamerabild finden | Apache License 2.0 |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) von Microsoft | führt das Modell auf dem PC aus | MIT |
| [Avalonia](https://avaloniaui.net/) | Oberfläche | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | Zeichnen | MIT |
| [QRCoder](https://github.com/codebude/QRCoder) | QR-Codes | MIT |
| Fluent System Icons | Symbole (siehe `Holm.App/Assets/HolmIcons-LICENSE.txt`) | MIT |

## Die Modelle

Die beiden Modelle (`yolox_tiny.onnx`, `yolox_s.onnx`) sind **nicht** im Quellcode und nicht in der App. Sie liegen unverändert als Dateien im Release
[models-1](https://github.com/navinscheuer-cpu/Holm-for-windows-better-version/releases/tag/models-1). Holm lädt sie auf Wunsch einmal herunter und prüft die
SHA-256-Prüfsumme:

| Datei | Größe | SHA-256 |
| --- | --- | --- |
| `yolox_tiny.onnx` | 20 219 662 Byte | `427cc366d34e27ff7a03e2899b5e3671425c262ea2291f88bb942bc1cc70b0f7` |
| `yolox_s.onnx` | 35 858 002 Byte | `c5c2d13e59ae883e6af3b45daea64af4833a4951c92d116ec270d9ddbe998063` |

Quelle der Originale: <https://github.com/Megvii-BaseDetection/YOLOX/releases/tag/0.1.1rc0>. Der Lizenztext von YOLOX (Apache License 2.0) steht unter
<https://github.com/Megvii-BaseDetection/YOLOX/blob/main/LICENSE>.
