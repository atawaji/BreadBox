# License & Credits

BreadBox Aim is **source-available**, not open-source. This file holds the licensing terms, the
source-available rationale, and the credits.

## License - PolyForm Noncommercial

BreadBox Aim is licensed under the **PolyForm Noncommercial 1.0.0** license, inherited from its upstream
project Aimmy. The full, governing text is in the [`LICENSE`](LICENSE) file at the repository root
(Licensor: BabyHamsta, MarsQQ).

**You may:**

- Read, run and modify BreadBox Aim for personal use
- Fork it on GitHub and contribute pull requests back
- Translate the UI and share models
- Share your modifications anywhere **non-commercial** - with friends, on Discord, on YouTube

**You may not:**

- Sell BreadBox Aim or any derivative
- Bundle it into a paid product
- Put it behind paywalls, ads or "verify you're human" gates
- Use it as the base for a commercial competing product

"Non-Commercial Use" means any use or activity where a fee is not charged, the purpose is not the sale
of a good or service, and the use is not intended to produce a profit. If you're using BreadBox Aim
privately, sharing it with friends, or improving it for the community - you're fine. If you're charging
money, running ads, or building a business on top of it - you're not.

## Why source-available, not open-source?

We encourage users to modify BreadBox Aim however they see fit, but **we do not want a third party to
profit off the software**. We'd rather have a smaller, healthier community than a bigger, exploited one.
Thank you for respecting that.

## Upstream & credits

BreadBox Aim is a derivative of [Babyhamsta/Aimmy](https://github.com/Babyhamsta/Aimmy), the open-source
AI aim-assist project by Babyhamsta and MarsQQ, and keeps its PolyForm Noncommercial 1.0.0 license and
attribution.

BreadBox Aim itself is part of the [BreadBox](https://github.com/atawaji/BreadBox) ecosystem. It ships no
direct mouse or gamepad output: aiming, triggers, rapid fire and anti-recoil are contributed to the running
[Bread](https://github.com/atawaji/BreadBox) host as virtual Xbox controller state over Bread's local
integration bridge (`pad.full` + `state.read`). The vendored integration client source lives in
`src/Bread.Integrations.Client` and `src/Bread.Integrations.Protocol` (see
`src/Bread.Integrations.VENDORED.md`).

Third-party libraries include Nextended, ONNX Runtime (DirectML / CUDA), OpenCvSharp, Tesseract, SharpDX,
Vortice, WPF-UI, MaterialDesignThemes, Accord.Statistics, MdXaml and kli.Localize; each remains under its
own license.
