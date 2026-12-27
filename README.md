# Kill Switch

**A per-app VPN kill switch for Windows.** The apps you choose can reach the internet only through your VPN. When the VPN drops, they go offline instead of exposing your real IP address.

[فارسی](#فارسی) · [English](#english) · [Download KillSwitch.exe](https://github.com/aliahmadi1382/Kill_Switch/raw/main/KillSwitch.exe)

| VPN connected | VPN down |
| :---: | :---: |
| <img src="docs/protected.png" width="300" alt="Protected: selected apps go out through the VPN"> | <img src="docs/vpn-down.png" width="300" alt="VPN is down: selected apps are offline"> |

---

## فارسی

<div dir="rtl">

### این برنامه چه کار می‌کند؟

برنامه‌هایی که انتخاب می‌کنید فقط از راه VPN به اینترنت می‌رسند. وقتی VPN قطع باشد، اینترنت همان برنامه‌ها بسته می‌ماند تا IP واقعی شما دیده نشود. بقیه‌ی برنامه‌ها مثل قبل کار می‌کنند.

- **انتخاب برنامه:** ChatGPT، مرورگر، تلگرام یا هر فایل `exe` دیگر. برنامه‌های Microsoft Store هم پشتیبانی می‌شوند.
- **پوشش آپدیت‌ها:** فایل‌های اجرایی جدیدی که در پوشه‌ی برنامه ساخته شوند خودکار زیر پوشش می‌روند.
- **Claude در همه‌ی مرورگرها:** با یک کلید، claude.ai و API آن در هر برنامه‌ای فقط از راه VPN باز می‌شوند. این گزینه از اول روشن است.
- **محافظت در پس‌زمینه:** با بستن پنجره یا راه‌اندازی دوباره‌ی ویندوز، محافظت ادامه دارد.

این برنامه خودش VPN نیست. باید یک VPN جداگانه داشته باشید.

### پیش‌نیازها

- ویندوز ۱۰ یا ۱۱، نسخه‌ی ۶۴ بیتی (x64)
- دسترسی مدیر (Administrator) برای نصب
- یک VPN که در ویندوز کارت شبکه‌ی مجازی بسازد

### نصب

1. فایل [KillSwitch.exe](https://github.com/aliahmadi1382/Kill_Switch/raw/main/KillSwitch.exe) را دانلود و اجرا کنید.
2. فایل امضای دیجیتال ندارد، پس ممکن است SmartScreen هشدار بدهد. اگر فایل را از همین ریپازیتوری گرفته‌اید و به آن اعتماد دارید، «More info» و بعد «Run anyway» را بزنید. می‌توانید به‌جای آن، برنامه را [خودتان از روی کد بسازید](#ساخت-از-روی-کد).
3. «Install protection» را بزنید و درخواست دسترسی ویندوز را تأیید کنید.
4. VPN خود را وصل کنید.
5. «Add app» را بزنید و برنامه‌هایتان را اضافه کنید.

وقتی بالای پنجره «Protected» نوشته شد، محافظت فعال است. حالا می‌توانید پنجره را ببندید.

### اگر VPN شما شناخته نشد

این‌ها خودکار شناخته می‌شوند: Windscribe، OpenVPN، WireGuard، NordVPN، ProtonVPN، Mullvad، ExpressVPN، Surfshark، Cloudflare WARP، CyberGhost و Private Internet Access.

برای بقیه، اول VPN را وصل کنید، بعد «Trusted VPNs» را باز کنید و آن را روشن کنید. فقط اتصالی را روشن کنید که مطمئن هستید VPN است.

خودِ برنامه‌ی VPN را به فهرست محافظت اضافه نکنید، چون دیگر نمی‌تواند وصل شود.

### استفاده با v2ray

باید حالت TUN روشن باشد. Kill Switch کارت شبکه‌ی VPN را می‌شناسد و حالت System Proxy کارت شبکه نمی‌سازد. مراحل برای v2rayN:

1. برنامه‌ی v2rayN را با «Run as administrator» باز کنید و «Enable Tun» را روشن کنید.
2. به سرور وصل شوید.
3. در Kill Switch، «Trusted VPNs» را باز کنید و کارت شبکه‌ی v2ray را روشن کنید. نام آن به نسخه‌ی برنامه بستگی دارد و معمولاً چیزی مثل `singbox_tun` یا `xray_tun` است.
4. وقتی «Protected» نوشته شد، محافظت فعال است.

اگر TUN خاموش باشد، حتی با v2ray وصل هم «VPN is down» می‌بینید. برنامه‌هایی که از پروکسی سیستم استفاده می‌کنند ممکن است باز شوند، ولی بقیه‌ی برنامه‌های انتخاب‌شده آفلاین می‌مانند.

- خود v2rayN را به فهرست محافظت اضافه نکنید.
- سایت‌هایی که در Routing روی direct هستند با IP واقعی شما باز می‌شوند و Kill Switch جلوی آن را نمی‌گیرد.

### وضعیت‌ها

| نوشته‌ی پنجره | معنی |
| --- | --- |
| Protected | VPN وصل است و برنامه‌ها فقط از آن رد می‌شوند. |
| VPN is down | VPN قطع است و برنامه‌های انتخاب‌شده آفلاین‌اند. |
| Protection is off | محافظت را خاموش کرده‌اید و برنامه‌ها بدون VPN هم وصل می‌شوند. |
| Not fully protected | ویندوز آخرین تغییر را نپذیرفته است. برنامه دوباره تلاش می‌کند. |
| Service not answering | سرویس جواب نمی‌دهد. برنامه‌های محافظت‌شده آفلاین می‌مانند. |

### چطور کار می‌کند؟

برنامه منتظر قطع شدن VPN نمی‌ماند. قانون مسدودسازی همیشه در Windows Filtering Platform برقرار است و فقط مسیر VPN استثنا شده است. وقتی VPN قطع می‌شود، تنها مسیر باز هم از بین می‌رود. اگر سرویس برنامه از کار بیفتد، استثنا حذف می‌شود ولی مسدودسازی می‌ماند.

### محدودیت‌ها

- **سایت‌های دیگر:** به‌جز Claude، محافظت در سطح برنامه است. برای محافظت از سایت‌های دیگر، کل مرورگر را اضافه کنید.
- **منابع جانبی Claude:** claude.ai بعضی فایل‌ها و بررسی‌ها (مثل hCaptcha) را از سرورهای دیگری می‌گیرد که در محدوده‌ی IP آن نیستند. برای پوشش کامل، مرورگر را هم اضافه کنید.
- **DNS:** نام سایت‌ها را خود ویندوز می‌پرسد. هنگام قطعی، ارائه‌دهنده‌ی اینترنت ممکن است نام سایت را ببیند.
- **پروکسی محلی:** اگر برنامه از پروکسی روی همین کامپیوتر استفاده کند (مثل v2rayN در حالت proxy)، این قانون شامل ترافیک آن پروکسی نمی‌شود. از حالت TUN استفاده کنید.
- **ابزارهای مشترک:** ابزارهایی مثل `git`، `curl`، WebView2 یا WSL که برنامه اجرا می‌کند، جداگانه حساب می‌شوند.
- **شبکه‌ی محلی:** برنامه‌های محافظت‌شده بدون VPN به دستگاه‌های شبکه‌ی خانگی هم وصل نمی‌شوند.
- **اطلاعات قبلی:** سایتی که قبلاً IP واقعی شما را دیده، آن را فراموش نمی‌کند.

### حذف یا نصب نسخه‌ی جدید

از Settings ← Apps ← Kill Switch برنامه را حذف کنید. سرویس، تنظیمات و همه‌ی قوانین پاک می‌شوند و برنامه‌ها دوباره بدون VPN هم وصل می‌شوند.

برای نصب نسخه‌ی جدید، نسخه‌ی قبلی را حذف و فایل جدید را اجرا کنید. فهرست برنامه‌ها را باید دوباره بسازید.

### ساخت از روی کد

به Visual Studio یا دانلود اضافه نیازی نیست. از کامپایلر C# خود ویندوز استفاده می‌شود. کد را از دکمه‌ی Code ← Download ZIP بگیرید، از حالت فشرده خارج کنید و داخل پوشه‌اش این دستور را در PowerShell بزنید:

</div>

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

<div dir="rtl">

فایل `KillSwitch.exe` در همان پوشه ساخته می‌شود.

### لایسنس

این پروژه با [لایسنس MIT](LICENSE) منتشر شده است. استفاده، تغییر و بازنشر آن آزاد است، به شرطی که متن لایسنس همراهش بماند.

</div>

---

## English

### What it does

The apps you select can reach the internet only through a VPN you trust. If the VPN drops, those apps go offline so your real IP address is not exposed. Everything else on the computer keeps working as before.

- **Choose any app:** ChatGPT, a browser, Telegram or any other `.exe`. Microsoft Store apps work too.
- **Updates are covered:** new executables that appear in a protected app's folder are added automatically.
- **Claude in every browser:** one switch makes claude.ai and the Claude API reachable only through the VPN, in any program. It is on by default.
- **Runs in the background:** protection continues after you close the window or restart Windows.

This is not a VPN. You need one of your own.

### Requirements

- Windows 10 or 11, 64-bit (x64)
- Administrator permission to install
- A VPN that creates a virtual network adapter in Windows

### Install

1. Download [KillSwitch.exe](https://github.com/aliahmadi1382/Kill_Switch/raw/main/KillSwitch.exe) and run it.
2. The file is not digitally signed, so SmartScreen may warn you. If you got it from this repository and trust it, choose **More info**, then **Run anyway**. You can also [build it yourself](#build-from-source).
3. Click **Install protection** and accept the Windows permission prompt.
4. Connect your VPN.
5. Click **Add app** and add the apps you want to protect.

Protection is active when the window says **Protected**. You can then close the window.

### If your VPN is not recognized

These are trusted automatically: Windscribe, OpenVPN, WireGuard, NordVPN, ProtonVPN, Mullvad, ExpressVPN, Surfshark, Cloudflare WARP, CyberGhost and Private Internet Access.

For any other VPN, connect it first, then open **Trusted VPNs** and switch it on. Only trust a connection you are sure is a VPN.

Do not add the VPN app itself to the protected list, because it could no longer connect.

### Using v2ray

TUN mode must be on. Kill Switch recognizes a VPN by its network adapter, and System Proxy mode does not create one. For v2rayN:

1. Open v2rayN with **Run as administrator** and turn on **Enable Tun**.
2. Connect to your server.
3. In Kill Switch, open **Trusted VPNs** and switch on the v2ray adapter. Its name depends on the version and is usually something like `singbox_tun` or `xray_tun`.
4. Protection is active when the window says **Protected**.

With TUN off, you will see **VPN is down** even while v2ray is connected. Apps that use the system proxy may still work, but other selected apps stay offline.

- Do not add v2rayN itself to the protected list.
- Sites set to **direct** in v2ray's routing rules open with your real IP address, and Kill Switch does not stop that.

### Status messages

| Window text | Meaning |
| --- | --- |
| Protected | The VPN is up and the selected apps can only use it. |
| VPN is down | The selected apps are offline until the VPN returns. |
| Protection is off | You turned protection off. Apps can connect without the VPN. |
| Not fully protected | Windows rejected the last change. The app keeps retrying. |
| Service not answering | The service is not responding. Protected apps stay offline. |

### How it works

Kill Switch does not wait to detect a disconnect. It keeps permanent block rules in the Windows Filtering Platform and makes one exception, for traffic on a trusted VPN adapter. When the VPN goes down, the only open path goes with it. If the service crashes, Windows removes the exception and keeps the block rules.

| File | Role |
| --- | --- |
| `src/Wfp.cs` | Windows Filtering Platform rules and the Anthropic IP ranges |
| `src/Engine.cs` | Configuration, app file discovery and rule updates |
| `src/Tunnels.cs` | VPN adapter detection |
| `src/Service.cs` | Windows service, installer and local communication with the window |
| `src/Catalog.cs` | List of installed and running apps |
| `src/App.cs`, `src/Window.xaml`, `src/Flow.cs` | User interface |

Installing creates a Windows service named `KillSwitchGuard`, a sign-in task that opens the window, a Start menu shortcut, and the folders `C:\Program Files\KillSwitch` and `C:\ProgramData\KillSwitch`.

The "Claude in every browser" option uses the [IP ranges published by Anthropic](https://platform.claude.com/docs/en/api/ip-addresses). If they change, update the list in `src/Wfp.cs` and rebuild. This project is not affiliated with Anthropic.

### Limitations

- **Other websites:** apart from Claude, protection works per app. To protect other sites, add the whole browser.
- **Claude's third-party resources:** claude.ai loads some files and checks, such as hCaptcha, from servers outside those IP ranges. Add your browser as well for full coverage.
- **DNS:** Windows resolves site names, not the app. While the VPN is down, your internet provider may see the names being looked up.
- **Local proxies:** if an app uses a proxy on the same computer, such as v2rayN in proxy mode, the proxy's own traffic is not covered. Use TUN mode.
- **Shared tools:** tools an app launches, such as `git`, `curl`, WebView2 or WSL, count as separate programs.
- **Local network:** without the VPN, protected apps cannot reach devices on your home network either.
- **Past visits:** a site that has already seen your real IP address will not forget it.

### Uninstall or upgrade

Go to **Settings → Apps → Kill Switch** and uninstall. This removes the service, settings and all rules, so your apps can connect without the VPN again.

To install a new version, uninstall the old one and run the new file. You will need to add your apps again.

### Build from source

You don't need Visual Studio or any downloads. The script uses the C# compiler included with Windows. Get the code with **Code → Download ZIP**, extract it, and run this in PowerShell inside the folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

`KillSwitch.exe` is created in the same folder.

### License

Released under the [MIT License](LICENSE). You may use, change and share it as long as you keep the license text.
