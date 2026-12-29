param(
    [string]$SourceRoot = $PSScriptRoot,
    [string]$Destination = (Join-Path $PSScriptRoot 'dist/README.txt')
)

$ErrorActionPreference = 'Stop'

function Convert-MarkdownToPlainText([string]$Text) {
    # Keep code examples and URLs readable in a plain text editor.
    $Text = [regex]::Replace($Text, '(?m)^\|[^\r\n]*\|\r?\n\|[ :|\-]+\|\r?\n(?:\|[^\r\n]*\|(?:\r?\n|$))+', {
        param($match)
        $rows = $match.Value -split '\r?\n'
        $lines = foreach ($row in $rows | Select-Object -Skip 2) {
            if ([string]::IsNullOrWhiteSpace($row)) { continue }
            $cells = @($row.Trim('|') -split '(?<!\\)\|' | ForEach-Object { $_.Trim().Replace('\|', '|') })
            if ($cells.Count -ge 2) { "- " + $cells[0] + " — " + ($cells[1..($cells.Count - 1)] -join ' · ') }
        }
        ($lines -join "`n") + "`n"
    })
    $Text = $Text -replace '(?im)^\s*```[^\r\n]*\r?\n?', ''
    $Text = $Text -replace '(?is)<img\b[^>]*>', ''
    $Text = $Text -replace '(?is)<a\b[^>]*>\s*</a>', ''
    $Text = $Text -replace '(?i)<br\s*/?>', ' — '
    $Text = $Text -replace '(?i)</?(?:table|tr|td|p|h[1-6]|strong|em)\b[^>]*>', ''
    $Text = $Text -replace '(?is)<a\s+href="([^"]+)"[^>]*>(.*?)</a>', '$2 ($1)'
    $Text = $Text -replace '!\[([^\]]*)\]\([^)]*\)', '$1'
    $Text = [regex]::Replace($Text, '\[([^\]]+)\]\(([^)]+)\)', {
        param($match)
        $label = $match.Groups[1].Value
        $url = $match.Groups[2].Value
        if ($url.StartsWith('#') -or $url.StartsWith('Documentation/')) { $label }
        else { "$label ($url)" }
    })
    $Text = $Text -replace '(?m)^#{1,6}\s+', ''
    $Text = $Text -replace '\*\*([^*]+)\*\*', '$1'
    $Text = $Text -replace '`([^`\r\n]+)`', '$1'
    $Text = $Text -replace '(?m)^\s*\|\s*:?-[-: |]*\|\s*$', ''
    $Text = $Text -replace '(?m)^\s*---\s*$', ''
    $Text = [System.Net.WebUtility]::HtmlDecode($Text)
    $Text = $Text -replace '(?m)^\s*—\s*$', ''
    $Text = $Text -replace '(?m)[ \t]+$', ''
    $Text = $Text -replace '(\r?\n){3,}', "`n`n"
    return $Text.Trim()
}

$readme = Get-Content -LiteralPath (Join-Path $SourceRoot 'README.md') -Raw -Encoding UTF8
$changelog = Get-Content -LiteralPath (Join-Path $SourceRoot 'CHANGELOG.md') -Raw -Encoding UTF8
# The canonical changelog is appended below; omit its copy from the Markdown body.
$readme = [regex]::Replace($readme, '(?ms)^## Changelog[ \t]*\r?\n.*?(?=^## (?!\d)|\z)', '')
$body = (Convert-MarkdownToPlainText $readme) + "`n`n" +
    ('=' * 72) + "`nCHANGELOG`n" + ('=' * 72) + "`n`n" +
    (Convert-MarkdownToPlainText $changelog) + "`n"
$directory = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Destination))
[IO.Directory]::CreateDirectory($directory) | Out-Null
[IO.File]::WriteAllText($Destination, $body, [Text.UTF8Encoding]::new($true))
if ((Get-Item -LiteralPath $Destination).Length -eq 0) { throw 'README.txt generation failed.' }
