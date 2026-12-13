$ErrorActionPreference = 'Stop'
$revision = '65727574dfcd264acbb0c3e07860e4e9e9b22185' # tessdata_fast 4.1.0
$dataDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\dependencies\ocr\tessdata'
$models = @{
    eng = '7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2'
    chi_sim = 'A5FCB6F0DB1E1D6D8522F39DB4E848F05984669172E584E8D76B6B3141E1F730'
}
New-Item -ItemType Directory -Force -Path $dataDirectory | Out-Null
foreach ($language in $models.Keys) {
    $destination = Join-Path $dataDirectory ($language + '.traineddata')
    if (-not (Test-Path -LiteralPath $destination)) {
        $download = $destination + '.download'
        Invoke-WebRequest -Uri "https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/$revision/$language.traineddata" -OutFile $download -UseBasicParsing -TimeoutSec 120
        if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $models[$language]) { throw "OCR model hash verification failed: $language" }
        Move-Item -LiteralPath $download -Destination $destination
    }
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $models[$language]) { throw "OCR model hash verification failed: $language" }
}
