$env:DOTNET_CLI_HOME = "$PSScriptRoot\.dotnet"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:DOTNET_NOLOGO = "1"
$env:NUGET_PACKAGES = "$PSScriptRoot\.nuget"

dotnet run --project "$PSScriptRoot\AuraliaLan.csproj" --urls "http://0.0.0.0:5080"
