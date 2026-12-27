# Run at a clean commit already pushed to main. Does not create or overwrite a repo.
param(
    [switch]$Publish,[string]$GitHubCli="gh",
    [string]$CertificateThumbprint,[string]$SignTool="signtool.exe",[switch]$AllowSelfSigned
)
$ErrorActionPreference="Stop"
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $config = Get-Content -Raw -LiteralPath desktop/release.json | ConvertFrom-Json
    $repo = $config.repo
    $v = $config.version
    if($repo -cnotmatch '^[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/FlowMerge$' -or $v -notmatch '^\d+\.\d+\.\d+$'){throw "Configure desktop/release.json first."}
    $key = go run ./cmd/flow-sign public
    if($LASTEXITCODE -or $key -cne $config.publicKey){throw "This Windows user does not own the pinned signing key."}
    if($Publish){
        $owner = & $GitHubCli api user --jq .login
        if($LASTEXITCODE -or "$owner/FlowMerge" -cne $repo){throw "Incorrect GitHub account."}
        $commit = git rev-parse HEAD
        if($LASTEXITCODE -or !$commit){throw "No commit to publish."}
        $changes = git status --porcelain
        if($LASTEXITCODE -or $changes){throw "Use a clean working tree."}
        $remote = & $GitHubCli api "repos/$repo/commits/main" --jq .sha
        if($LASTEXITCODE -or ($commit -ne $remote)){throw "Push the current commit to main before releasing."}
    }
    if($Publish -and !$CertificateThumbprint){throw 'An Authenticode certificate is required to publish a release.'}
    $signing=@{CertificateThumbprint=$CertificateThumbprint; SignTool=$SignTool; AllowSelfSigned=$AllowSelfSigned}
    & .\desktop\build.ps1 -Test @signing
    $vi = (Get-Item dist/FlowMerge.exe).VersionInfo
    if($vi.FileVersion -ne "$v.0" -or $vi.ProductName -ne 'FlowMerge'){throw 'Unexpected EXE metadata.'}
    & .\scripts\installer.ps1
    if($CertificateThumbprint){& .\scripts\sign-windows.ps1 @signing -Artifact 'FlowMerge-Setup-x64.msi'}
    go run ./cmd/flow-sign sign -repo $repo -version $v -dir dist
    if($LASTEXITCODE){throw 'Signing failed.'}
    $msi = "dist/FlowMerge-Setup-x64.msi"
    $line = (Get-FileHash $msi -Algorithm SHA256).Hash.ToLowerInvariant() + "  FlowMerge-Setup-x64.msi" + [char]10
    [IO.File]::AppendAllText((Join-Path (Get-Location) 'dist/SHA256SUMS.txt'),$line,[Text.UTF8Encoding]::new($false))
    $assets = @($msi,"dist/FlowMerge.exe","dist/flowmerge.json","dist/flowmerge.sig","dist/SHA256SUMS.txt")
    if($Publish){
        & $GitHubCli release create "v$v" --target $commit --repo $repo --title "FlowMerge $v | Windows x64" --notes-file docs/release.md --latest @assets
        if($LASTEXITCODE){throw 'Release creation failed. No existing release will be overwritten.'}
        $meta=& $GitHubCli api "repos/$repo/releases/tags/v$v" | ConvertFrom-Json
        if($LASTEXITCODE -or $meta.draft -or $meta.prerelease){throw 'Public release unavailable.'}
        foreach($p in $assets) {
            $local = Get-Item -LiteralPath $p
            $match = @($meta.assets | Where-Object { $_.name -ceq $local.Name })
            $digest = 'sha256:'+(Get-FileHash -LiteralPath $p).Hash.ToLowerInvariant()
            if($match.Count -ne 1 -or $match[0].size -ne $local.Length -or $match[0].digest -ne $digest){throw "Asset mismatch $p"}
        }
        Write-Output $meta.html_url
    }else{
        Get-Item -LiteralPath $assets | Select-Object Name,Length
    }
} finally {Pop-Location}
