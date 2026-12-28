# Makes a site of each kind from the packages in artifacts/, and stops if one has as much as an unused using.
$ErrorActionPreference = 'Stop'
$artifacts = Join-Path (Split-Path $PSScriptRoot) 'artifacts'
$folder = Join-Path ([IO.Path]::GetTempPath()) "barebone-check-$PID"
New-Item -ItemType Directory $folder | Out-Null

# The sites are below these, so the rules apply to them without being a part of them.
Set-Content "$folder/Directory.Build.props" @'
<Project>
  <PropertyGroup>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <!-- Unused usings are only found along with the documentation. Nobody has to write it, though. -->
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
    <NoWarn>$(NoWarn);CS1591</NoWarn>
    <!-- A new one can turn up any day, and should not stop a build. -->
    <WarningsNotAsErrors>NU1901;NU1902;NU1903;NU1904</WarningsNotAsErrors>
  </PropertyGroup>
</Project>
'@
Set-Content "$folder/.editorconfig" @'
root = true

[*.cs]
end_of_line = lf
csharp_style_namespace_declarations = file_scoped:warning
dotnet_diagnostic.IDE0005.severity = warning
dotnet_diagnostic.IDE0044.severity = warning
dotnet_diagnostic.IDE0051.severity = warning
dotnet_diagnostic.IDE0052.severity = warning
dotnet_diagnostic.IDE0055.severity = warning
dotnet_diagnostic.IDE0059.severity = warning
dotnet_diagnostic.IDE0060.severity = warning
dotnet_diagnostic.IDE0161.severity = warning
'@

try {
    $package = Get-Item "$artifacts/Neoteric.Barebone.Templates.*.nupkg" | Sort-Object LastWriteTime | Select-Object -Last 1
    dotnet new install $package.FullName --debug:custom-hive "$folder/hive" | Out-Null
    if ($LASTEXITCODE) { throw "$($package.Name) cannot be installed." }

    foreach ($template in 'barebone', 'barebone-alloy') {
        foreach ($cms in 12, 13) {
            $site = "$folder/$template-$cms"
            dotnet new $template -n Check.Site -o $site --cms $cms --debug:custom-hive "$folder/hive" | Out-Null
            if ($LASTEXITCODE) { throw "$template cannot be made for CMS $cms." }

            # Barebone itself comes from here, as this version may not be published yet.
            $config = (Get-Content "$site/nuget.config" -Raw).Replace('https://api.nuget.optimizely.com/v3/index.json" />', "https://api.nuget.optimizely.com/v3/index.json`" />`n    <add key=`"local`" value=`"$artifacts`" />")
            $config = $config.Replace('</packageSourceMapping>', '<packageSource key="local"><package pattern="Neoteric.Barebone" /><package pattern="Neoteric.Barebone.*" /></packageSource></packageSourceMapping>')
            Set-Content "$site/nuget.config" $config

            Write-Host "Checking $template for CMS $cms"
            dotnet build $site -v q -nologo
            if ($LASTEXITCODE) { throw "$template for CMS $cms is not clean." }
        }
    }
}
finally {
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
}
