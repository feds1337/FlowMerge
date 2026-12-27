param(
    [switch]$Preview,[string]$WintunDirectory,[switch]$Test,
    [string]$CertificateThumbprint,[string]$SignTool="signtool.exe",[switch]$AllowSelfSigned
)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $dist=Join-Path (Get-Location) 'dist'
    New-Item -ItemType Directory -Force $dist | Out-Null
    $release=Get-Content -LiteralPath desktop\release.json -Raw | ConvertFrom-Json
    if($release.version -cnotmatch '^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$'){throw 'Expected numeric X.Y.Z'}
    if($release.repo -and $release.repo -cnotmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,38}/FlowMerge$'){throw 'Unexpected update repository'}
    if($release.publicKey -cnotmatch '^[A-Za-z0-9+/]{43}=$' -or [Convert]::FromBase64String($release.publicKey).Length -ne 32){throw 'Invalid publisher key'}
    $semver=$release.version
    $flags="-s -w -X main.buildRepo=$($release.repo) -X main.buildVersion=$semver -X main.publisherKey=$($release.publicKey)"
    $cs=@"
using System.Reflection;
[assembly: AssemblyVersion("$semver.0")]
[assembly: AssemblyFileVersion("$semver.0")]
namespace FlowMerge { internal static class ReleaseInfo { public const string Version="$semver"; } }
"@
    [IO.File]::WriteAllText((Join-Path $dist 'Version.cs'),$cs)
    if($Test){
        go vet ./...
        if($LASTEXITCODE){throw 'go vet failed'}
        go test ./...
        if($LASTEXITCODE){throw 'go test failed'}
    }
    go build -buildvcs=false -trimpath -ldflags $flags -o dist\FlowCore.exe ./cmd/flow
    if($LASTEXITCODE){throw 'core build failed'}
    $signing=@{CertificateThumbprint=$CertificateThumbprint; SignTool=$SignTool; AllowSelfSigned=$AllowSelfSigned}
    if($CertificateThumbprint -and !$Preview){& .\scripts\sign-windows.ps1 @signing -Artifact 'FlowCore.exe'}
    if(!$WintunDirectory){
        $WintunDirectory=Join-Path $env:ProgramFiles 'net-merge'
        if(!(Test-Path -LiteralPath (Join-Path $WintunDirectory 'wintun.dll'))){
            $WintunDirectory=Join-Path $dist 'driver'
            & .\scripts\fetch-wintun.ps1 -OutDir $WintunDirectory
        }
    }
    $dll=Join-Path $WintunDirectory 'wintun.dll'
    if((Get-FileHash -LiteralPath $dll).Hash -ne 'E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE'){
        throw 'Expected official Wintun 0.14.1 for Windows x64.'
    }
    $sig=Get-AuthenticodeSignature -LiteralPath $dll
    if($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notlike '*WireGuard LLC*'){throw 'Unexpected Wintun signer.'}
    Copy-Item -LiteralPath $dll,(Join-Path $WintunDirectory 'wintun-LICENSE.txt') -Destination $dist -Force
    $licenses=Join-Path $dist 'Component-Licenses.txt'
    $goroot=go env GOROOT
    $body="Go runtime" + [Environment]::NewLine + [IO.File]::ReadAllText((Join-Path $goroot 'LICENSE'))
    $modules=go list -deps -f '{{if .Module}}{{.Module.Dir}}{{end}}' ./cmd/flow | Sort-Object -Unique
    if($LASTEXITCODE){throw 'go list failed'}
    foreach($m in $modules){
        if(!$m -or ($m -eq (Get-Location).Path)){continue}
        $label=$m -replace '^.*[\\/]pkg[\\/]mod[\\/]',''
        foreach($f in (Get-ChildItem -LiteralPath $m -File | Where-Object Name -Match '^(LICENSE|NOTICE)(\.txt|\.md)?$')){
            $body+=[Environment]::NewLine + $label + ' / ' + $f.Name + [Environment]::NewLine + [IO.File]::ReadAllText($f.FullName)
        }
    }
    [IO.File]::WriteAllText($licenses,$body)
    $net=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
    $opts=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/win32icon:desktop\FlowMerge.ico',
        '/r:System.Xaml.dll','/r:System.Core.dll','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
        "/r:$net\WPF\WindowsBase.dll","/r:$net\WPF\PresentationCore.dll","/r:$net\WPF\PresentationFramework.dll")
    foreach($file in @('desktop\Panel.xaml','desktop\ru.json','desktop\FlowMerge.ico','dist\FlowCore.exe','dist\wintun.dll','dist\wintun-LICENSE.txt','LICENSE','THIRD-PARTY-NOTICES.md','dist\Component-Licenses.txt')){
        $opts+='/resource:'+$file+','+[IO.Path]::GetFileName($file)
    }
    if($Preview){$opts+=@('/define:PREVIEW','/target:exe','/out:dist\Preview.exe')}
    else{$opts+=@('/target:winexe','/win32manifest:desktop\FlowMerge.manifest','/out:dist\FlowMerge.exe')}
    & "$net\csc.exe" @opts desktop\App.cs desktop\Motion.cs desktop\Settings.cs desktop\Locale.cs desktop\Updates.cs desktop\Status.cs desktop\SpeedPlot.cs desktop\Preview.cs dist\Version.cs
    if($LASTEXITCODE){throw 'Panel build failed'}
    if($CertificateThumbprint -and !$Preview){& .\scripts\sign-windows.ps1 @signing -Artifact 'FlowMerge.exe'}
    if($Preview){
        & .\dist\Preview.exe
        if($LASTEXITCODE){throw 'Panel test failed'}
    }
} finally { Pop-Location }
