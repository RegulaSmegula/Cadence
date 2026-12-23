# Builds the installer: artifacts\Cadence-Setup-<version>.exe. Needs Inno Setup 7 (winget install JRSoftware.InnoSetup.7).
# -Dev makes the development version instead ("Cadence (Dev)": own folder, data and shortcut), to test with.
param(
    [string]$Version, # default: the one in Directory.Build.props
    [switch]$Dev
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not $Version) { $Version = ([xml](Get-Content "$root\Directory.Build.props")).SelectSingleNode('//Version').InnerText }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version $Version should look like 1.2.3" }
$iscc = 'HKCU:', 'HKLM:' | ForEach-Object { Get-ItemProperty "$_\Software\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 7*" -ErrorAction SilentlyContinue } |
    ForEach-Object { Join-Path $_.InstallLocation 'ISCC.exe' } | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 7 is not installed: winget install JRSoftware.InnoSetup.7' }

# A build folder of its own, emptied first: nothing of a dev build can end up in a release, or the other way round.
$build = "$root\artifacts\build\$(if ($Dev) { 'dev' } else { 'release' })-$Version"
if (Test-Path $build) { Remove-Item $build -Recurse -Force }
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer" # Native AOT looks for vswhere.exe
dotnet restore "$root\Cadence.slnx" --artifacts-path $build
if ($LASTEXITCODE) { throw 'restore failed' }
dotnet publish "$root\src\Cadence.App" -c Release --artifacts-path $build "-p:Version=$Version" "-p:DevIdentity=$([bool]$Dev)".ToLower()
if ($LASTEXITCODE) { throw 'publish failed' }
$app = (Get-Item "$build\publish\Cadence.App\*").FullName
$product = (Get-Item "$app\Cadence.Tray.exe").VersionInfo
if ($product.ProductName -ne $(if ($Dev) { 'Cadence (Dev)' } else { 'Cadence' }) -or $product.ProductVersion -ne $Version) { throw "wrong build: $product" }

# The licences of everything that ends up in the app, from the packages it was built with.
$licenses = New-Item -ItemType Directory "$app\licenses"
Copy-Item "$root\LICENSE" "$licenses\Cadence.txt"
Copy-Item "$root\installer\licenses\*" $licenses
$packages = (dotnet nuget locals global-packages --list) -replace '^global-packages: ', ''
$used = (Get-Content "$build\obj\Cadence.App\project.assets.json" -Raw | ConvertFrom-Json)
$versions = @{}
$used.libraries.PSObject.Properties.Name | ForEach-Object { $id, $v = $_ -split '/'; $versions[$id] = $v }
$runtime = ($used.project.frameworks.PSObject.Properties.Value.downloadDependencies | Where-Object name -eq 'Microsoft.NETCore.App.Runtime.NativeAOT.win-x64').version -replace '^\[([^,]+).*', '$1'
foreach ($l in @(
        @('.NET', "microsoft.netcore.app.runtime.nativeaot.win-x64\$runtime", 'LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT'),
        @('Windows App SDK', "microsoft.windowsappsdk.runtime\$($versions['Microsoft.WindowsAppSDK.Runtime'])", 'license.txt', 'NOTICE.txt'),
        @('WinUI', "microsoft.windowsappsdk.winui\$($versions['Microsoft.WindowsAppSDK.WinUI'])", 'license.txt', 'NOTICE.txt'),
        @('WebView2', "microsoft.web.webview2\$($versions['Microsoft.Web.WebView2'])", 'LICENSE.txt', 'NOTICE.txt'),
        @('MVVM Toolkit', "communitytoolkit.mvvm\$($versions['CommunityToolkit.Mvvm'])", 'License.md', 'ThirdPartyNotices.txt'))) {
    Copy-Item (Join-Path $packages "$($l[1])\$($l[2])") "$licenses\$($l[0]).txt"
    Copy-Item (Join-Path $packages "$($l[1])\$($l[3])") "$licenses\$($l[0]) - third-party notices.txt"
}

$options = @("/DVersion=$Version", "/DSource=$app", "/O$root\artifacts", '/Qp')
if ($Dev) { $options += '/DDev' }
& $iscc @options "$root\installer\Cadence.iss"
if ($LASTEXITCODE) { throw 'Inno Setup failed' }
Get-Item "$root\artifacts\$(if ($Dev) { 'Cadence-Dev' } else { 'Cadence' })-Setup-$Version.exe"
