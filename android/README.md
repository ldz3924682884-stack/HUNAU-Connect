# Android 1.1

[返回项目首页](../README.md) · [下载 APK](https://github.com/ldz3924682884-stack/HUNAU-Connect/releases/download/v1.1/HUNAU-Android.apk)

**从 1.0 升级**　直接打开新 APK 并选择「更新」。包名和签名保持一致，原来保存的账号可以继续使用。请勿先卸载或清除数据。

1.1 修复了重连时可能沿用旧联网状态、过早关闭认证页的问题。每次重连都从头检测，在同一个 Wi-Fi 上连续两次通过外网检查才显示成功。首次通过后会等待 2 秒再复查。成功页会显示检测时间，回到前台时会重新检测。

## 使用

1. 将 HUNAU-Android.apk 传到手机，在文件管理器中打开安装。安装包由本项目的本地密钥签名。若系统需要安装授权，只为此次使用的文件管理器临时授权，装好后即可关闭。无需关闭系统安全检查。
2. 首次打开「HUNAU 联网」，在手机里输入自己的统一身份认证账号和密码，点「保存并连接」。未连接校园网时点「选择 Wi-Fi」，从系统面板选 HUNAU。认证前若提示暂时不能上网，请保持连接并回到应用。
3. 下次连上 HUNAU，点开应用。手机能读取 Wi-Fi 名称时会自动查找入口，有需要时尝试一次登录。保持应用在前台，等到助手显示带检测时间的「Wi-Fi 已联网」再点「完成」。
4. 如果出现「确认当前 Wi-Fi」，可以在确认已连 HUNAU 后点「我已连接 HUNAU，继续」。也可以选择「允许自动识别 Wi-Fi」，按系统提示授予使用期间的精确位置权限。部分系统还需打开定位开关。权限仅用于读取网络名称，程序不请求坐标。
5. 需要验证码时在学校页面手动完成。遇到错误提示可点「退出」或「取消」，再点「清除账号或换号」后重新输入。清除仅删除本应用保存的本机账号，不会注销学校侧已有设备。

## 连接排查

- 学校网页提示已登录时，助手会继续检查 Wi-Fi 是否能访问外网。如果持续提示「外网尚未确认」，先查看页面是否有验证码或在线设备上限提示。确认仍连接 HUNAU 后，可点右上角「重连」重新获取认证入口，无需清除账号。
- 如果检测站点都不可用，助手也可能无法确认联网。可用浏览器检查其他外网页面，排查时注意手机是否改用了移动数据。
- 若系统自行切回流量或其他 Wi-Fi，请在 Wi-Fi 面板重新选择 HUNAU 再试。应用仅尝试把自身网络请求绑定到当前 Wi-Fi，不修改系统代理、VPN、DNS 或路由设置。
- 页面未能加载时，检查手机日期、网络信号和 WebView 版本。证书出错时应用会停止，勿在异常页面输入密码。学校改版、不同的手机版表单或设备上限都可能需要手动处理。
- 本版在 Android 模拟器上离线测试，实际校园网的入口跳转、机型兼容性、验证要求和联网结果仍需实机确认。

## 数据与网络

凭据在手机上单独设置，使用 Android Keystore 密钥和 AES-GCM 加密后保存在应用的免备份目录。应用不包含真实账号和密码，不提供后台常驻、广告、统计、云同步或第三方中转。正式版窗口启用防截屏。自动填充限于通过系统证书检查的 https://sso.hunau.edu.cn 登录页。网关取得学校认证回调后才可能放行，应用本身无法改变学校策略。

入口探测使用 HTTP 访问 1.2.3.4 和 www.msftconnecttest.com/connecttest.txt，识别学校跳转。外网检查通过选定的 Wi-Fi，使用 HTTPS 读取 www.baidu.com 或 www.bing.com 的 robots.txt 前 4 KiB 并检查响应内容。检测不携带账号密码，不使用缓存，不跟随重定向。检查失败会重新计数，同一认证页不会重复自动提交。

## 在 Windows 上构建安卓版

在仓库的 android 目录打开 PowerShell。此版本使用 JDK 25、Android SDK Platform 37.0、Build Tools 36.0.0 构建。使用本机已安装的 SDK，不需要 Gradle 或联网下载依赖。JAVA_HOME 指向 JDK 目录，Android SDK 默认使用用户目录的 AppData\Local\Android\Sdk。可通过 -JavaHome、-Sdk、-Platform 和 -BuildTools 指定路径与版本。

```powershell
.\build.ps1
.\build.ps1 -Fixture
```

正式包位于上一级的 android-stage\HUNAU-Android.apk。首次构建在上一级 android-signing 下生成本机签名密钥和由当前 Windows 用户 DPAPI 保护的口令。源码压缩包不含私钥。换电脑独立生成的签名无法覆盖安装原签名版本。

- test/RulesTest.java、test/DiscoveryTest.java 和 test/ReconnectTest.java 是普通 JVM 的离线测试。用 javac -encoding UTF-8 --release 8 将它们与 src 下的 PortalRules.java、Discovery.java、Verification.java 一起编译，运行 cn.hunauhelper.local 包里的三个测试入口，无需访问网络。
- Fixture.apk 是独立包名的离线测试版，不申请 INTERNET 权限。仅用于空白测试模拟器。使用 adb shell am start -S -W -n cn.hunauhelper.local.fixture/cn.hunauhelper.local.FixtureActivity --ez run true 运行，使用 adb logcat -s CampusTest:I 查看虚构输入测试的结果。测试会清除该测试包保存的模拟数据。正式 APK 不含测试 Activity。

