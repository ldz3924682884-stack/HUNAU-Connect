. "$PSScriptRoot\flags.ps1"
& $csc /target:exe /main:Tests /out:Check.exe @common Tests.cs
if($LASTEXITCODE){throw "compilation"}
.\Check.exe
if($LASTEXITCODE){throw "tests"}
& $csc /target:exe /define:LOCAL_FIXTURE /main:LocalTest /out:LocalTest.exe @common LocalTest.cs RouteTest.cs LeaseDnsTest.cs
if($LASTEXITCODE){throw "test compilation"}
.\LocalTest.exe
if($LASTEXITCODE){throw "login tests"}
