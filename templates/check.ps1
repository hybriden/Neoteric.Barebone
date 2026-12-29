# Makes a site of each kind from the packages in artifacts/, and stops if one has as much as an unused using.
$ErrorActionPreference = 'Stop'
$artifacts = Join-Path (Split-Path $PSScriptRoot) 'artifacts'
$folder = Join-Path ([IO.Path]::GetTempPath()) "barebone-check-$PID"
New-Item -ItemType Directory $folder | Out-Null

# The sites have their rules in .editorconfig. This is above them, and turns the warnings into errors.
Set-Content "$folder/Directory.Build.props" @'
<Project>
  <PropertyGroup>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <!-- A new one can turn up any day, and should not stop a build. -->
    <WarningsNotAsErrors>NU1901;NU1902;NU1903;NU1904</WarningsNotAsErrors>
  </PropertyGroup>
</Project>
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

            if ($template -eq 'barebone' -and $cms -eq 13) {
                # The front end below starts with the types of this site.
                (Get-Content "$site/Check.Site.csproj" -Raw).Replace('<DefaultItemExcludes>', "<BareboneGraph>$folder/content.ts</BareboneGraph><DefaultItemExcludes>") | Set-Content "$site/Check.Site.csproj"
            }

            Write-Host "Checking $template for CMS $cms"
            dotnet build $site -v q -nologo
            if ($LASTEXITCODE) { throw "$template for CMS $cms is not clean." }
        }
    }

    Write-Host 'Checking barebone-next'
    $front = "$folder/barebone-next"
    dotnet new barebone-next -n Check.Front -o $front --debug:custom-hive "$folder/hive" | Out-Null
    if ($LASTEXITCODE) { throw 'barebone-next cannot be made.' }
    if (Compare-Object (Get-Content "$folder/content.ts") (Get-Content "$front/src/content.ts")) {
        throw 'templates/barebone-next/src/content.ts is not what the barebone template makes. Copy it from there.'
    }

    $react = Join-Path (Split-Path $PSScriptRoot) 'src/Neoteric.Barebone.React'
    Push-Location $front
    try {
        # The npm package comes from here as well. The build only needs a key, not one that works.
        # npm on Windows evaluates its arguments again, so they can only be plain variables.
        npm pack $react --pack-destination $folder --silent | Out-Null
        if ($LASTEXITCODE) { throw 'neoteric-barebone-react cannot be packed.' }
        $tarball = (Get-Item "$folder/neoteric-barebone-react-*.tgz").FullName
        npm install $tarball --no-audit --no-fund --loglevel error
        if ($LASTEXITCODE) { throw 'The packages of barebone-next cannot be installed.' }
        $env:GRAPH_KEY = 'check'
        $env:CMS_URL = 'https://localhost:5000'
        npm run build --silent
        if ($LASTEXITCODE) { throw 'barebone-next cannot be built.' }
    }
    finally {
        Pop-Location
        Remove-Item Env:GRAPH_KEY, Env:CMS_URL -ErrorAction SilentlyContinue
    }
}
finally {
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
}
