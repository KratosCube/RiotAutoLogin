param([string]$ExpectedVersion)
$ErrorActionPreference = 'Stop'
$version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Directory.Build.props must define a stable version.' }
if ($ExpectedVersion -and $version -ne $ExpectedVersion) {
    throw "Release tag version $ExpectedVersion differs from source version $version. Update Directory.Build.props and README before releasing."
}
$readme = Get-Content README.md -Raw
if ($readme -notmatch "(?m)^# .*RiotAutoLogin v$([regex]::Escape($version))\r?$" -or
    !$readme.Contains("badge/version-$version-blue.svg")) {
    throw "README title and version badge must match $version."
}
$project = [xml](Get-Content RiotAutoLogin/RiotAutoLogin.csproj -Raw)
foreach ($name in @('Version', 'AssemblyVersion', 'FileVersion')) {
    if ($project.SelectNodes("/Project/PropertyGroup/$name").Count -gt 0) {
        throw "Define $name only in Directory.Build.props."
    }
}
Write-Host "Version metadata is consistent: $version"
