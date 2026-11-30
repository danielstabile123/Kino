# Gera os PDFs da entrega a partir dos HTML, usando o Microsoft Edge (headless):
#   Relatorio-Executivo.pdf, Manual-do-Usuario.pdf e Entrega-Final.pdf (os dois juntos - formato de envio da atividade).
# Uso (na raiz do repositorio):  powershell -ExecutionPolicy Bypass -File docs\gerar-pdfs.ps1
# As capturas de tela do manual devem estar em docs\img\ com os nomes indicados nas molduras (01-login.png, ...).

$ErrorActionPreference = 'Continue'
$docs = Split-Path -Parent $MyInvocation.MyCommand.Path
$edge = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { Write-Error "Microsoft Edge nao encontrado."; exit 1 }

# Monta Entrega-Final.html = corpo do relatorio + quebra de pagina + corpo do manual
function Get-Corpo([string]$arquivo) {
    $t = [IO.File]::ReadAllText((Join-Path $docs $arquivo), [Text.Encoding]::UTF8)
    $i = $t.IndexOf('<body>') + 6
    return $t.Substring($i, $t.LastIndexOf('</body>') - $i)
}
$manual = [IO.File]::ReadAllText((Join-Path $docs 'Manual-do-Usuario.html'), [Text.Encoding]::UTF8)
$head = $manual.Substring(0, $manual.IndexOf('<body>')) -replace '<title>.*</title>', '<title>Kino - Entrega Final</title>'
$final = $head + "<body>`n" + (Get-Corpo 'Relatorio-Executivo.html') + "`n<div class=""quebra""></div>`n" + (Get-Corpo 'Manual-do-Usuario.html') + "`n</body></html>"
[IO.File]::WriteAllText((Join-Path $docs 'Entrega-Final.html'), $final, (New-Object Text.UTF8Encoding $false))

foreach ($nome in 'Relatorio-Executivo', 'Manual-do-Usuario', 'Entrega-Final') {
    $html = Join-Path $docs "$nome.html"
    $pdf  = Join-Path $docs "$nome.pdf"
    if (Test-Path $pdf) { Remove-Item $pdf }
    $url  = ([Uri]$html).AbsoluteUri
    & $edge --headless=new --disable-gpu --no-pdf-header-footer --run-all-compositor-stages-before-draw `
        --virtual-time-budget=4000 "--print-to-pdf=$pdf" $url 2>$null | Out-Null
    $tentativas = 0
    while (-not (Test-Path $pdf) -and $tentativas -lt 30) { Start-Sleep -Milliseconds 500; $tentativas++ }
    Write-Host ("{0} -> {1:N0} KB" -f $pdf, ((Get-Item $pdf).Length / 1KB))
}
