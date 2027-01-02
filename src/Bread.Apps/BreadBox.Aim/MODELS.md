# Models

BreadBox Aim loads ONNX detection models from `bin\models` next to `BreadAim.exe` (local content, not
committed). The app ships with `default.onnx` / `default.fp16.onnx` built in; any other `.onnx` file you
place in `bin\models` appears on the **Models** page and refreshes automatically when the folder changes.

## Naming convention

If you share a model and want to be credited, name it:

```
[Game Name / Model Name] by [Your Handle]
```

Anonymous models can simply use `[Game Name / Model Name]`.

## Model requirements & tips

- YOLOv8 architecture exported to ONNX with NCHW input, output raw detections (`1 x (4 + classes) x N`).
- Input image size can be anything from 192 to 1280 (multiple of 32); BreadBox Aim reads it from the ONNX
  metadata and supports dynamic input shapes.
- Multi-class models are supported - list class names in the `names` custom metadata field (Ultralytics
  convention `{0: "Enemy", 1: "Teammate"}` etc.). Per-class priorities, anchors and ignore rules can be set
  per Aim profile.
- Include thousands of varied images (different maps, weapons, lighting, view angles) - detection quality
  is bottlenecked by training data, not by inference.
- Test in-game with the **Show Detected Player** overlay enabled to verify class confidences are reasonable.

## Configs and profiles

Configs (`.cfg`) and trigger / aim / anti-recoil profiles are saved under `bin\configs` and
`bin\anti_recoil_configs` next to `BreadAim.exe`; user settings live under `%LocalAppData%\BreadBox\Aim`.
Logs are written to `%LocalAppData%\BreadBox\Aim\logs`.
