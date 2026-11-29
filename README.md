<div align="center">

<img src="src/Wel3aTweaker/Assets/logo.png" width="96" alt="Wel3a Tweaker logo">

# ولعة — Wel3a Tweaker

**ويندوز أخف، وألعاب أسرع.** تويكات آمنة للويندوز + بوستر بتشغّله قبل اللعبة وبيرجّع كل حاجة لما تقفلها.

**A lighter Windows and faster games.** Safe Windows tweaks + a booster you run before playing that puts everything back when you quit.

[![Download](https://img.shields.io/github/v/release/davidwel3a/wel3a-tweaker?label=Download&color=F2762E)](https://github.com/davidwel3a/wel3a-tweaker/releases/latest)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)

**[wel3a.pp.ua/wel3a-tweaker](https://wel3a.pp.ua/wel3a-tweaker/)** · [العربي](#عربي) · [English](#english)

<img src="docs/screenshots/booster-en.png" width="820" alt="Booster">

</div>

---

<div dir="rtl">

## عربي

### التحميل

نزّل `Wel3aTweaker.exe` من **[آخر إصدار](https://github.com/davidwel3a/wel3a-tweaker/releases/latest)** وشغّله. أول مرة هيسألك تثبّته على الجهاز ولا تشغّله من غير تثبيت.

- ملف واحد صغير، شغال على Windows 10 و 11 من غير ما تسطّب أي حاجة تانية (.NET Framework 4.8 موجود في الويندوز أصلاً).
- بيطلب صلاحيات Admin عشان يقدر يغيّر إعدادات الويندوز.
- بيتحدّث لوحده: لما ينزل إصدار جديد هيظهرلك زرار "تحديث جديد" تحت.

### فيها إيه

| | |
|---|---|
| **التويكات** | 15 تويكة للأداء والماوس والخصوصية. كل تويكة بسويتش، وبترجع زي ما كانت بالظبط لو قفلتها. |
| **البوستر** | قبل اللعبة: يقفل أو يخفّض أولوية البرامج اللي تختارها، يوقف التحديثات مؤقتاً، يفضّي الرامات، ويحط الطاقة على أعلى أداء. وبعدها يفتح اللعبة بأولوية عالية، ولما تقفلها يرجّع كل حاجة. |
| **بوست أثناء اللعب** | اللعبة مفتوحة أصلاً؟ دوس **Ctrl+Alt+B** من جوّاها. |
| **البحث عن الألعاب** | بيلاقي ألعابك من Steam و Epic و Riot و GOG و Ubisoft لوحده. |
| **VALORANT** | بيدوس Play في Riot Client لوحده. |
| **ملخص الجلسة** | بعد كل جلسة: مدة اللعب، استهلاك المعالج والذاكرة، وأكتر برامج كانت بتاكل موارد في الخلفية. |
| **بدء التشغيل** | قفّل البرامج اللي بتفتح مع الويندوز، بنفس طريقة Task Manager. |
| **التنظيف** | ملفات مؤقتة، كاش التحديثات، تقارير الكراش، وسلة المهملات. |
| **عربي / English** | زرار في شريط العنوان. |

<div align="center">
<img src="docs/screenshots/tweaks-ar.png" width="49%" alt="التويكات">
<img src="docs/screenshots/session-report-ar.png" width="49%" alt="ملخص الجلسة">
</div>

### الأمان: إزاي كل حاجة بترجع

- **أول مرة** بنغيّر أي قيمة في الريجستري بنحفظ القيمة الأصلية، ولما تقفل التويكة بترجع زي ما كانت بالظبط.
- "تطبيق المقترح" بيعمل **نقطة استعادة** للويندوز قبل أي حاجة.
- البوستر بيحفظ حالته، فلو البرنامج اتقفل والبوست شغال، تقدر ترجّع كل حاجة لما تفتحه تاني.
- الإزالة من "إضافة أو إزالة البرامج" بتسألك ترجّع كل التويكات قبل ما تشيل البرنامج.
- مفيش أي حاجة بتلمس Windows Defender أو ملفات السيستم، ولا بتوقف التحديثات بشكل دائم.

### التويكات

| التويكة | بتعمل إيه | مقترحة |
|---|---|---|
| Ultimate Performance | خطة طاقة أعلى أداء | ✔ |
| Game Mode | تشغيل وضع الألعاب | ✔ |
| Game DVR | إيقاف التسجيل في الخلفية | ✔ |
| MMCSS | أولوية أعلى للألعاب (`SystemResponsiveness=10`، Games = High) | ✔ |
| Network Throttling | `NetworkThrottlingIndex=0xFFFFFFFF` | ✔ |
| HAGS | Hardware-accelerated GPU scheduling | |
| تسريع الماوس | إلغاء Enhance pointer precision | ✔ |
| Sticky Keys | إيقاف رسالة Shift ×5 | ✔ |
| الأنيميشن والشفافية | تقفيل الشفافية والأنيميشن | |
| قوائم أسرع | `MenuShowDelay=100` | ✔ |
| تأخير الـ Startup | `StartupDelayInMSec=0` | ✔ |
| بحث Bing في Start | إيقافه | ✔ |
| الإعلانات والاقتراحات | ContentDeliveryManager + Advertising ID | ✔ |
| التليميتري | إيقاف DiagTrack | ✔ |
| أبلكيشنز الخلفية | منع أبلكيشنز الـ Store من الشغل في الخلفية | |

### البوستر بالتفصيل

| الخطوة | التفاصيل | بترجع بعد اللعب؟ |
|---|---|---|
| البرامج | لكل برنامج: سيبه / خفّض (يفضل شغال بأولوية Below normal، زي Discord للفويس) / اقفل. الويندوز واللانشرز والـ anti-cheat والألعاب مش بتظهر في القايمة. | الأولوية بترجع، واللي اتقفل بيتفتح تاني (اختياري) |
| الخدمات | Windows Update، BITS، Delivery Optimization، Windows Search | بتشتغل تاني |
| خطة الطاقة | Ultimate Performance (بيعملها لو مش موجودة) | بترجع للي كانت |
| الذاكرة | Empty working sets + flush modified + purge standby list. أثناء اللعب بيفضّي برامج الخلفية بس، من غير ما يلمس اللعبة. | — |
| DNS | `DnsFlushResolverCache` | — |
| أولوية اللعبة | High أول ما اللعبة تفتح | — |
| كارت الشاشة | اللعبة تشتغل على الكارت الأقوى (نفس إعداد Graphics في الويندوز) | — |

اللعبة بتتفتح **كيوزر عادي مش Admin** ومن الفولدر بتاعها (عن طريق Explorer: `IShellDispatch2.ShellExecute`)، عشان الـ overlays بتاعة Steam وDiscord واللانشرز تشتغل صح.

### البحث التلقائي عن الألعاب

بيقرا سجلات اللانشرز نفسها، من غير ما يشغّل أي حاجة:

| اللانشر | منين | التشغيل |
|---|---|---|
| Steam | `libraryfolders.vdf` + `appmanifest_*.acf` (كل المكتبات) | `steam://rungameid/<id>` |
| Epic | `ProgramData\Epic\...\Manifests\*.item` | `com.epicgames.launcher://apps/...` |
| Riot | `RiotClientInstalls.json` + `product_settings.yaml` | `RiotClientServices.exe --launch-product=...` |
| GOG | `HKLM\...\GOG.com\Games` | الـ exe مباشرة |
| Ubisoft | `HKLM\...\Ubisoft\Launcher\Installs` | `uplay://launch/<id>/0` |

اسم عملية اللعبة بيتحدد لوحده: لو عليها Easy Anti-Cheat بيتقرا من `EasyAntiCheat\Settings.json`، ولو Unreal بيختار `*-Shipping.exe`، وإلا بيختار أكبر exe بعد استبعاد اللانشرز والـ crash handlers والأدوات.

### VALORANT وألعاب Riot

Riot قافلة التشغيل الأوتوماتيك من عندها (`autoLaunch.disabled`)، فالكلاينت بيفتح صفحة اللعبة بس. البوستر بيستخدم الـ API المحلي بتاع Riot Client (`127.0.0.1`، بالباسورد اللي في `Riot Client\Config\lockfile`)، وده نفس اللي زرار Play بيستخدمه:

1. بيستنى `GET /product-launcher/v1/products/valorant/patchlines/live/eligibility` يرجّع `true`، يعني انت مسجّل دخول واللعبة متحدّثة.
2. بيبعت `POST /product-launcher/v1/products/valorant/patchlines/live`.
3. لو اللعبة فتحت قبلها لأنك دوست Play بنفسك، مش بيبعت حاجة.

ده API مش رسمي، فلو Riot غيّرته هيظهرلك في السجل إنك تدوس Play بنفسك.

</div>

---

## English

### Download

Grab `Wel3aTweaker.exe` from the **[latest release](https://github.com/davidwel3a/wel3a-tweaker/releases/latest)** and run it. The first time, it asks whether to install it or run it without installing.

- A single small exe for Windows 10 and 11. Nothing else to install (.NET Framework 4.8 ships with Windows).
- Runs as administrator so it can change Windows settings.
- Updates itself: an "Update" button appears in the status bar when a new release is out, and the download is checked against its SHA256 before it replaces anything.

### What it does

- **Tweaks.** 15 tweaks for performance, input, and privacy. Each one is a switch, and turning it off restores the exact original value.
- **Booster.** Before a game it closes or de-prioritises the apps you pick, pauses updates and indexing, frees memory, and switches to a max-performance power plan. Then it launches the game at high priority and restores everything when you quit.
- **Boost while playing.** Press **Ctrl+Alt+B** inside the game. It never closes or trims the game itself.
- **Game detection** for Steam, Epic, Riot, GOG, and Ubisoft, including the real process name of each game.
- **VALORANT.** It presses Play in Riot Client for you through the client's local API.
- **Session summary.** After each session you see time played, CPU and memory usage, and the background apps that used the most CPU.
- **Startup apps.** It turns them off the same way Task Manager does, so nothing is deleted.
- **Cleaner.** Temp files, the Windows Update cache, crash dumps, and the Recycle Bin.
- **Arabic and English** interface.

### Safety

- The original value is backed up before any registry change.
- "Apply recommended" creates a System Restore point first.
- Boost state survives a crash or close, so you can restore it on the next launch.
- Uninstalling offers to revert every tweak.

---

## Build from source

You need the .NET SDK 6 or newer. The project targets .NET Framework 4.8.

```powershell
.\build.ps1          # builds dist\Wel3aTweaker.exe
```

### Publishing a release

1. Bump `<Version>` in `src/Wel3aTweaker/Wel3aTweaker.csproj`.
2. Create a fine-grained GitHub token with **Contents: Read and write** on this repo only, then run:

```powershell
$env:GITHUB_TOKEN = "<token>"
.\release.ps1 -Notes "What changed"
```

It builds the exe, writes `Wel3aTweaker.exe.sha256`, and creates release `v<version>` with both files. The app's updater (`Updater.Repo` in `Core/Updater.cs`) reads that release. Without a token, the script only builds and tells you which files to upload by hand.

### Project layout

```
src/Wel3aTweaker/
  App.xaml / App.xaml.cs      theme, startup, --uninstall
  MainWindow.xaml(.cs)        the UI (Arabic RTL / English LTR)
  Controls/Sparkline.cs       live CPU / memory chart
  Core/Tweaks.cs              tweak catalog (registry + power plan)
  Core/Reg.cs                 registry helpers + original-value backup
  Core/Booster.cs             boost, game watcher, session report, restore
  Core/GameScanner.cs         Steam / Epic / Riot / GOG / Ubisoft detection
  Core/RiotClient.cs          presses Play via Riot Client's local API
  Core/ShellLauncher.cs       launches games as the normal user
  Core/StartupManager.cs      startup apps (StartupApproved, like Task Manager)
  Core/Cleaner.cs             cleaner
  Core/Installer.cs           self-install / uninstall
  Core/Updater.cs             GitHub Releases updater (SHA256-verified)
  Core/Localization.cs        L.T("عربي", "English") + {l:Tr} for XAML
website/                      the home page (wel3a.pp.ua/wel3a-tweaker): one static index.html + images
tools/make-icon.ps1           draws the flame icon
build.ps1 / release.ps1       build and publish
```
