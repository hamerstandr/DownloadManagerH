$ErrorActionPreference='Stop'
dotnet run --project HSuite/Tests -c Release
if ($LASTEXITCODE) { exit 1 }
