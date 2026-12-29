# Tests and packs both package lines: 12.x for CMS 12 and 13.x for CMS 13. Graph is for CMS 13 only. The packages, and the template, end up in artifacts/.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

foreach ($cms in 12, 13) {
    dotnet test -c Release "-p:CmsVersion=$cms"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }

    $projects = @('Neoteric.Barebone', 'Neoteric.Barebone.Node') + @(if ($cms -eq 13) { 'Neoteric.Barebone.Graph' })
    foreach ($project in $projects) {
        dotnet pack "src/$project" -c Release "-p:CmsVersion=$cms" -o artifacts
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
    }
}

dotnet pack templates/Neoteric.Barebone.Templates.csproj -o artifacts
if ($LASTEXITCODE) { exit $LASTEXITCODE }

./templates/check.ps1
