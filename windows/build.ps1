. "$PSScriptRoot\flags.ps1"
& $csc /target:winexe /optimize+ /out:HUNAU.exe @common
if($LASTEXITCODE){throw 'compile failed'}

