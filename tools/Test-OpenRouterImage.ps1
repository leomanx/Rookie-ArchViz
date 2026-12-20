param(
    [Parameter(Mandatory)][string]$InputImage,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$KeyEnvironment = 'ARCHVIZ_OPENROUTER_API_KEY',
    [decimal]$BudgetUsd = 0.20,
    [switch]$Execute
)
# Explicit one-shot integration probe. Default is public pricing preflight only.
# Does not register AI images as identity-mock jobs or alter the source project.
$ErrorActionPreference = 'Stop'
$model = 'bytedance-seed/seedream-4.5'
$prompt = @'
Transform this exact Revit interior view into a photorealistic architectural material and lighting study. Preserve the camera perspective, framing, room proportions, all columns, ceiling beams, wall positions and every window and doorway. Do not add, remove, resize or relocate architectural openings. Keep the room unfurnished and free of people. Use warm off-white lime plaster walls and beams, a light warm-gray honed stone floor, realistic dark bronze window frames and clear glazing. Add believable soft daylight entering through the existing windows, natural bounce light, restrained contact shadows and subtle material texture. Maintain the original spatial layout and 16:9 composition. No text, watermark, new furniture, decorative fixtures or extra openings. This is a concept visualization, not construction documentation.
'@
$inputPath = (Resolve-Path -LiteralPath $InputImage).Path
$inputBytes = [IO.File]::ReadAllBytes($inputPath)
if ($inputBytes.Length -gt 16MB -or $inputBytes.Length -lt 24 -or $inputBytes[0] -ne 137 -or $inputBytes[1] -ne 80) { throw 'This probe requires a PNG input up to 16 MiB.' }
$sourceHash = (Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash.ToLowerInvariant()
$catalog = Invoke-RestMethod "https://openrouter.ai/api/v1/images/models/$model/endpoints" -TimeoutSec 30
$endpoint = @($catalog.endpoints | Where-Object provider_tag -eq 'seed')
if ($endpoint.Count -ne 1) { throw 'Expected Seed endpoint unavailable; no paid request sent.' }
$endpoint = $endpoint[0]
if ($endpoint.supported_parameters.input_references.max -lt 1 -or $endpoint.supported_parameters.resolution.values -notcontains '2K' -or $endpoint.supported_parameters.aspect_ratio.values -notcontains '16:9') { throw 'Required image-edit capabilities unavailable.' }
$estimate = [decimal]0
if (@($endpoint.pricing).Count -eq 0) { throw 'Missing prices.' }
foreach ($line in $endpoint.pricing) {
    if ($line.unit -ne 'image' -or $line.billable -notin @('input_image','output_image') -or $null -eq $line.cost_usd -or [decimal]$line.cost_usd -lt 0 -or $line.variant) { throw 'Unrecognized pricing; no paid request sent.' }
    $estimate += [decimal]$line.cost_usd
}
if ($estimate -gt $BudgetUsd -or $BudgetUsd -le 0) { throw 'Published estimated cost exceeds approved budget.' }
Write-Output "Preflight: $model via Seed, one input/one output, 2K 16:9; estimated USD $estimate; budget USD $BudgetUsd. No retries or fallbacks."
if (-not $Execute) { Write-Output 'Preflight only; no key read, no image uploaded.'; return }
$protectedKey = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'RookieArchViz/Secrets/openrouter.key'
if (Test-Path -LiteralPath $protectedKey) {
    $secure = ConvertTo-SecureString ([IO.File]::ReadAllText($protectedKey))
    try { $apiKey = [Net.NetworkCredential]::new('', $secure).Password }
    finally { $secure.Dispose() }
} else { $apiKey = [Environment]::GetEnvironmentVariable($KeyEnvironment) }
if ([string]::IsNullOrWhiteSpace($apiKey)) { throw 'API key environment variable is missing. Do not paste keys in chat.' }
$destination = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($destination) | Out-Null
# CreateNew prevents a repeated invocation from silently spending again after a lost response.
$marker = [IO.File]::Open((Join-Path $destination 'request-attempted.lock'), [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
$marker.Dispose()
$receiptPath = Join-Path $destination 'receipt.json'
$receipt = [ordered]@{
    version = 1; state = 'prepared'; startedUtc = [DateTimeOffset]::UtcNow.ToString('O'); model = $model; provider = 'seed';
    inputSha256 = $sourceHash; prompt = $prompt; resolution = '2K'; aspectRatio = '16:9'; count = 1;
    estimatedUsd = $estimate; approvedBudgetUsd = $BudgetUsd; actualCostUsd = $null; automaticRetries = 0;
    outputFile = $null; outputSha256 = $null; httpStatus = $null; elapsedSeconds = $null
}
function Save-Receipt { $receipt | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $receiptPath -Encoding utf8 }
Save-Receipt
$catalog | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath (Join-Path $destination 'pricing-capabilities.json') -Encoding utf8
[IO.File]::WriteAllBytes((Join-Path $destination 'input.png'), $inputBytes)
$handler = [Net.Http.HttpClientHandler]::new(); $handler.AllowAutoRedirect = $false
$client = [Net.Http.HttpClient]::new($handler); $client.Timeout = [TimeSpan]::FromMinutes(4)
$cancel = [Threading.CancellationTokenSource]::new([TimeSpan]::FromMinutes(4))
$request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Post, 'https://openrouter.ai/api/v1/images')
$request.Headers.Authorization = [Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $apiKey)
$payload = @{
    model = $model; prompt = $prompt; resolution = '2K'; aspect_ratio = '16:9'; n = 1;
    provider = @{ only = @('seed'); allow_fallbacks = $false };
    input_references = @(@{ type = 'image_url'; image_url = @{ url = 'data:image/png;base64,' + [Convert]::ToBase64String($inputBytes) } })
}
$request.Content = [Net.Http.StringContent]::new(($payload | ConvertTo-Json -Depth 8 -Compress), [Text.Encoding]::UTF8, 'application/json')
$response = $null; $watch = [Diagnostics.Stopwatch]::StartNew()
try {
    $receipt.state = 'request-started'; Save-Receipt
    $response = $client.SendAsync($request, [Net.Http.HttpCompletionOption]::ResponseHeadersRead, $cancel.Token).GetAwaiter().GetResult()
    $receipt.httpStatus = [int]$response.StatusCode
    if (-not $response.IsSuccessStatusCode) { throw 'Provider returned failure. No retry.' }
    $stream = $response.Content.ReadAsStreamAsync($cancel.Token).GetAwaiter().GetResult()
    $memory = [IO.MemoryStream]::new(); $buffer = [byte[]]::new(65536)
    try {
        while (($read = $stream.ReadAsync($buffer, 0, $buffer.Length, $cancel.Token).GetAwaiter().GetResult()) -gt 0) {
            if ($memory.Length + $read -gt 48MB) { throw 'Response exceeds probe limit.' }
            $memory.Write($buffer, 0, $read)
        }
        $result = [Text.Encoding]::UTF8.GetString($memory.ToArray()) | ConvertFrom-Json
    } finally { $stream.Dispose(); $memory.Dispose() }
    if (@($result.data).Count -ne 1 -or -not $result.data[0].b64_json) { throw 'Expected one image response.' }
    $outputBytes = [Convert]::FromBase64String($result.data[0].b64_json)
    if ($outputBytes.Length -lt 24 -or $outputBytes.Length -gt 32MB) { throw 'Invalid image size.' }
    $extension = if ($outputBytes[0] -eq 137 -and $outputBytes[1] -eq 80) { '.png' } elseif ($outputBytes[0] -eq 255 -and $outputBytes[1] -eq 216) { '.jpg' } else { throw 'Unsupported returned image encoding.' }
    $fileName = 'output' + $extension
    [IO.File]::WriteAllBytes((Join-Path $destination $fileName), $outputBytes)
    $receipt.outputFile = $fileName
    $receipt.outputSha256 = (Get-FileHash -LiteralPath (Join-Path $destination $fileName) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($null -ne $result.usage.cost) { $receipt.actualCostUsd = [decimal]$result.usage.cost }
    $receipt.state = 'completed'
} catch {
    $receipt.state = 'failed-or-unknown-no-retry'
    Write-Output 'Request did not yield a validated image. Check receipt HTTP status; no retry was made. A provider may charge for an interrupted request.'
} finally {
    $receipt.elapsedSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 2); Save-Receipt
    if ($null -ne $response) { $response.Dispose() }
    $request.Dispose(); $client.Dispose(); $handler.Dispose(); $cancel.Dispose(); $apiKey = $null; $payload = $null
}
Write-Output ($receipt | ConvertTo-Json -Depth 5)
if ($receipt.state -ne 'completed') { throw 'Image probe incomplete; do not repeat without checking the existing request.' }
