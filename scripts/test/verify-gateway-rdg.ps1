param(
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "../..")
$project = Join-Path $repoRoot "Services/ConduitLLM.Gateway/ConduitLLM.Gateway.csproj"
$generatedRoot = Join-Path `
    $repoRoot `
    "artifacts/conduit-gateway-rdg-$PID-$([Guid]::NewGuid().ToString('N'))"

try {
    $arguments = @(
        "build"
        $project
        "--configuration", "Release"
        "--maxcpucount:1"
        "--disable-build-servers"
        "-nr:false"
        "-t:Rebuild"
        "-p:EmitCompilerGeneratedFiles=true"
        "-p:CompilerGeneratedFilesOutputPath=$generatedRoot"
        "-p:UseSharedCompilation=false"
    )
    if ($NoRestore) {
        $arguments += "--no-restore"
    }

    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Gateway Release build failed with exit code $LASTEXITCODE."
    }

    $routeSources = @(
        Get-ChildItem `
            -Path $generatedRoot `
            -Recurse `
            -Filter "GeneratedRouteBuilderExtensions.g.cs" `
            -File
    )
    if ($routeSources.Count -eq 0) {
        throw "RequestDelegateGenerator did not emit GeneratedRouteBuilderExtensions.g.cs."
    }

    $routeSource = ($routeSources | ForEach-Object { Get-Content $_.FullName -Raw }) `
        -join [Environment]::NewLine
    $gatewayHandlers = [Regex]::Matches(
        $routeSource,
        "var handler = Cast\(del,[^\r\n]*ConduitLLM\.Gateway\.Endpoints\.")

    if ($gatewayHandlers.Count -ne 33) {
        throw "Expected 33 generated Gateway lambda endpoint handlers; found $($gatewayHandlers.Count)."
    }

    # File handlers inject a service outside the Endpoints namespace. The metadata
    # and content GETs have identical signatures and share a generated delegate.
    $fileHandlers = [Regex]::Matches(
        $routeSource,
        "var handler = Cast\(del,[^\r\n]*ConduitLLM\.Gateway\.Services\.Batches\.IBatchFileService\b")
    if ($fileHandlers.Count -ne 4) {
        throw "Expected 4 generated Gateway file handlers; found $($fileHandlers.Count)."
    }

    $batchHandlers = [Regex]::Matches(
        $routeSource,
        "var handler = Cast\(del,[^\r\n]*ConduitLLM\.Gateway\.Services\.Batches\.IBatchJobService\b")
    if ($batchHandlers.Count -ne 4) {
        throw "Expected 4 generated Gateway batch handlers; found $($batchHandlers.Count)."
    }

    Write-Host "Gateway RDG guard passed for 33 existing handlers, 4 file handlers, and 4 batch handlers."
}
finally {
    if (Test-Path -LiteralPath $generatedRoot) {
        $ownedPath = [IO.Path]::GetFullPath($generatedRoot)
        $artifactRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "artifacts"))
        if ([IO.Path]::GetDirectoryName($ownedPath) -cne $artifactRoot -or
            [IO.Path]::GetFileName($ownedPath) -cnotmatch '^conduit-gateway-rdg-[0-9]+-[0-9a-f]{32}$' -or
            ((Get-Item -LiteralPath $ownedPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Gateway RDG generated-directory cleanup ownership was rejected."
        }
        Remove-Item -LiteralPath $ownedPath -Recurse -Force
    }
}
