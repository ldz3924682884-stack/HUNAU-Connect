$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$common=@('/nologo','/codepage:65001','/platform:x64','/r:System.Security.dll','/r:System.Web.Extensions.dll','/win32manifest:app.manifest','/win32icon:wifi.ico','/resource:signin.js,signin.js')
foreach($n in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll','LICENSE.txt','NOTICE.txt'){
    if($n.EndsWith('.dll') -and (Get-AuthenticodeSignature "sdk\$n").Status -ne 'Valid'){ throw "SDK: $n" }
    if($n.StartsWith('Microsoft.')){$common+="/r:sdk\$n"}
    $common+="/resource:sdk\$n,$n"
}
$common+=@('Network.cs','Flow.cs','App.cs','Bundle.cs','Account.cs','Portal.cs','EntryPointFinder.cs','SchoolLink.cs','LeaseDns.cs','PortalProxy.cs')
