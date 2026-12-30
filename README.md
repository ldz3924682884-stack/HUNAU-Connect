# HUNAU Connect · 湖南农业大学校园网助手

在 Windows 或 Android 上使用本人的统一身份认证账号连接 HUNAU。首次保存账号后，下次打开助手即可尝试登录。遇到验证码或二次验证时，请在学校页面手动完成。

这是个人维护的非官方项目。使用时仍须遵守学校的账号、计费和在线设备数量规定。

## 下载安装

| 系统 | 下载 | 使用说明 | 源码 |
| --- | --- | --- | --- |
| Android 8.0 及以上 | [HUNAU-Android.apk · 1.1](https://github.com/ldz3924682884-stack/HUNAU-Connect/releases/download/v1.1/HUNAU-Android.apk) | [安卓使用及重连排查](android/README.md) | [Java](android/src) |
| Windows x64 | [HUNAU.exe](https://github.com/ldz3924682884-stack/HUNAU-Connect/releases/download/v1.1/HUNAU.exe) | [电脑使用及连接排查](windows/使用说明.txt) | [C#](windows) |

[查看发行说明及全部文件](https://github.com/ldz3924682884-stack/HUNAU-Connect/releases/tag/v1.1) · [校验 SHA-256](https://github.com/ldz3924682884-stack/HUNAU-Connect/releases/download/v1.1/SHA256SUMS.txt)

### 手机上使用

1. 安装 APK。已安装同一签名的 1.0 版时，直接选择更新即可保留原来的账号设置。
2. 在系统 Wi-Fi 列表选择 **HUNAU**，保持连接并回到助手。首次输入本人的账号和密码，点「保存并连接」。
3. 等待助手确认外网可用。1.1 版会在同一个 Wi-Fi 上间隔 2 秒复查，连续两次通过后才显示成功。如果学校页面已登录但仍无法上网，点右上角「重连」重新获取入口。

手机需要可用的 Android System WebView。若系统不允许读取 Wi-Fi 名称，可在确认已连接 HUNAU 后手动继续。

### 电脑上使用

1. 先在 Windows 的 Wi-Fi 列表中连接一次 **HUNAU**，让系统保存无线配置。电脑需装有 .NET Framework 4.8 和 Microsoft Edge WebView2 Runtime。
2. 双击 `HUNAU.exe`，输入本人的账号和密码，点「保存并连接」。启动助手可能会切换当前 Wi-Fi。
3. 需要修改或清除账号时，按住 Shift 打开程序，或使用 `--account` 参数。

Windows 程序未做代码签名。可在 PowerShell 中运行 `Get-FileHash .\HUNAU.exe -Algorithm SHA256`，与发行页校验文件核对，也可以从源码构建。

## 数据与隐私

- 凭据分别保存在本机。Windows 使用当前用户的 DPAPI，Android 使用 Android Keystore 和 AES-GCM。请勿在共用的系统账户里保存密码。
- 自动填写限于通过证书检查的学校登录页 https://sso.hunau.edu.cn 。应用使用 HTTP 探测校园网入口，并通过外部站点检测联网情况。这些探测不携带登录凭据。
- 清除本机账号不会注销学校服务器上的会话。遇到设备数限制，请通过学校自助服务处理。
- 提交问题时，请附系统版本、错误提示和出现问题的步骤。请勿上传学号、密码、验证码、完整认证链接、浏览器数据或签名密钥。

## 从源码构建

在 Windows 上下载并解压[本版完整源码](https://github.com/ldz3924682884-stack/HUNAU-Connect/archive/refs/tags/v1.1.zip)，在仓库根目录打开 PowerShell。

**Windows x64** 需要 .NET Framework 4.8 和 WebView2 Runtime。构建脚本会校验仓库内 WebView2 SDK 组件的数字签名。

~~~powershell
cd windows
.\build.ps1
.\test.ps1
~~~

**Android** 使用 JDK 25、Android SDK Platform 37.0 和 Build Tools 36.0.0。构建会在本机生成独立的签名密钥。自行签名的 APK 无法直接覆盖安装发行页的版本。详见[构建与测试说明](android/README.md)。

~~~powershell
cd android
.\build.ps1
~~~

离线测试覆盖了登录入口、表单识别和重连判断。真实登录还取决于校园网覆盖、校方页面和账号状态。

## 许可证

Copyright © 2026 ldz3924682884-stack

本项目原创代码采用 [GNU GPL 第 3 版](LICENSE)（GPL-3.0-only）。分发本程序或其修改版时，请遵守许可证并向接收者提供相应源码。程序按现状提供，不作担保。

Windows 版使用 Microsoft.Web.WebView2 SDK 1.0.4402.50，随附组件保留其[原始许可证](windows/sdk/LICENSE.txt)和[第三方声明](windows/sdk/NOTICE.txt)。
