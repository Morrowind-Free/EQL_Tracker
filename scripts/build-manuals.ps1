param(
    [string]$RepoRoot = (Split-Path $PSScriptRoot -Parent),
    [Parameter(Mandatory = $true)]
    [string]$OutputDir,
    [string]$ImagePrefix = 'docs/images/'
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Web

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

function Escape-Html([string]$text) {
    return [System.Net.WebUtility]::HtmlEncode($text)
}

function Get-HeadingSlug([string]$text) {
    $clean = $text -replace '<[^>]+>', ''
    $clean = $clean.Trim().ToLowerInvariant()
    $clean = $clean -replace '\s+', '-'
    $clean = [System.Text.RegularExpressions.Regex]::Replace($clean, '[^\p{L}\p{N}\-_]', '')
    return $clean
}

function Format-InlineMarkdown {
    param(
        [string]$Text,
        [string]$DocsDir,
        [string]$ImgPrefix
    )

    $tokens = [System.Collections.Generic.List[string]]::new()
    $addToken = {
        param([string]$html)
        $idx = $tokens.Count
        $tokens.Add($html)
        return "`u{E000}T$idx`u{E001}"
    }

    # Preserve <kbd>...</kbd>
    $work = [System.Text.RegularExpressions.Regex]::Replace($Text, '<kbd>(.*?)</kbd>', {
        param($m)
        return (& $addToken ("<kbd>" + (Escape-Html $m.Groups[1].Value) + "</kbd>"))
    })

    # Inline code `...`
    $work = [System.Text.RegularExpressions.Regex]::Replace($work, '`([^`]+)`', {
        param($m)
        return (& $addToken ("<code>" + (Escape-Html $m.Groups[1].Value) + "</code>"))
    })

    # Images ![alt](path)
    $work = [System.Text.RegularExpressions.Regex]::Replace($work, '!\[([^\]]*)\]\(([^)]+)\)', {
        param($m)
        $alt = Escape-Html $m.Groups[1].Value
        $rawSrc = $m.Groups[2].Value.Trim()
        if ($rawSrc -match '^images/(.+)$') {
            $rel = $Matches[1]
            $diskPath = Join-Path (Join-Path $DocsDir 'images') $rel
            if (-not (Test-Path -LiteralPath $diskPath)) {
                throw "Referenced documentation image not found: $diskPath"
            }
            $src = "$ImgPrefix$rel"
        } else {
            $src = $rawSrc
        }
        $imgHtml = "<figure class=`"doc-figure`"><img src=`"$src`" alt=`"$alt`" loading=`"lazy`" onclick=`"openLightbox(this)`" /><figcaption>$alt</figcaption></figure>"
        return (& $addToken $imgHtml)
    })

    # Links [text](url)
    $work = [System.Text.RegularExpressions.Regex]::Replace($work, '\[([^\]]+)\]\(([^)]+)\)', {
        param($m)
        $label = Escape-Html $m.Groups[1].Value
        $href = $m.Groups[2].Value.Trim()
        $href = switch ($href) {
            'USER_GUIDE.en.md' { 'User_Guide.html' }
            'USER_GUIDE.zh-CN.md' { '使用说明书.html' }
            '../README.md' { 'README.txt' }
            '../README.zh-CN.md' { 'README.txt' }
            default { $href }
        }
        $targetAttr = if ($href -match '^https?://') { ' target="_blank" rel="noopener noreferrer"' } else { '' }
        return (& $addToken ("<a href=`"" + (Escape-Html $href) + "`"$targetAttr>$label</a>"))
    })

    # Escape remaining plain text
    $work = Escape-Html $work

    # Bold **...** and Italic *...*
    $work = [System.Text.RegularExpressions.Regex]::Replace($work, '\*\*(.+?)\*\*', '<strong>$1</strong>')
    $work = [System.Text.RegularExpressions.Regex]::Replace($work, '(?<!\*)\*([^*]+?)\*(?!\*)', '<em>$1</em>')

    # Restore tokens
    for ($i = 0; $i -lt $tokens.Count; $i++) {
        $work = $work.Replace("`u{E000}T$i`u{E001}", $tokens[$i])
    }

    return $work
}

function Convert-MarkdownToManualHtml {
    param(
        [string]$MdPath,
        [string]$HtmlPath,
        [string]$Title,
        [string]$Subtitle,
        [string]$OtherLangLabel,
        [string]$OtherLangHref,
        [string]$TocTitle,
        [string]$ThemeBtnLabel,
        [string]$ImagePrefix
    )

    $docsDir = Split-Path $MdPath -Parent
    $lines = Get-Content -LiteralPath $MdPath -Encoding UTF8

    # Skip top HTML <p align="right">...</p> and <div align="center">...</div> header blocks
    $startIdx = 0
    while ($startIdx -lt $lines.Count) {
        $t = $lines[$startIdx].Trim()
        if ($t -eq '' -or $t.StartsWith('<p ') -or $t.StartsWith('<a ') -or $t.StartsWith('<strong') -or $t -eq '</p>' -or
            $t.StartsWith('<div ') -or $t.StartsWith('<img ') -or $t.StartsWith('<h1>') -or $t.StartsWith('<p>') -or $t -eq '</div>') {
            $startIdx++
            continue
        }
        if ($t -eq '---') {
            $startIdx++
            break
        }
        break
    }

    $bodySb = [System.Text.StringBuilder]::new()
    $tocItems = [System.Collections.Generic.List[hashtable]]::new()

    $i = $startIdx
    $inTocSection = $false

    while ($i -lt $lines.Count) {
        $line = $lines[$i]
        $trimmed = $line.Trim()

        # Skip the Markdown Table of Contents section (rendered in sidebar instead)
        if ($trimmed -match '^##\s+(目录|Table of Contents)\s*$') {
            $inTocSection = $true
            $i++
            continue
        }
        if ($inTocSection) {
            if ($trimmed -eq '---') {
                $inTocSection = $false
            }
            $i++
            continue
        }

        if ($trimmed -eq '') {
            $i++
            continue
        }

        if ($trimmed -eq '---') {
            [void]$bodySb.AppendLine('<hr />')
            $i++
            continue
        }

        # Headings
        if ($trimmed -match '^(#{1,3})\s+(.+)$') {
            $level = $Matches[1].Length
            $rawHeading = $Matches[2].Trim()
            $slug = Get-HeadingSlug $rawHeading
            $inline = Format-InlineMarkdown -Text $rawHeading -DocsDir $docsDir -ImgPrefix $ImagePrefix
            if ($level -in 2, 3) {
                $tocItems.Add(@{ Level = $level; Id = $slug; Text = (Escape-Html $rawHeading) })
            }
            [void]$bodySb.AppendLine("<h$level id=`"$slug`">$inline</h$level>")
            $i++
            continue
        }

        # Fenced code block
        if ($trimmed -match '^```(.*)$') {
            $lang = $Matches[1].Trim()
            $codeLines = [System.Collections.Generic.List[string]]::new()
            $i++
            while ($i -lt $lines.Count -and $lines[$i].Trim() -ne '```') {
                $codeLines.Add($lines[$i])
                $i++
            }
            $i++ # skip closing ```
            $encodedCode = Escape-Html ($codeLines -join "`n")
            [void]$bodySb.AppendLine("<pre><code class=`"lang-$lang`">$encodedCode</code></pre>")
            continue
        }

        # Blockquote / GitHub Alert
        if ($trimmed.StartsWith('>')) {
            $quoteLines = [System.Collections.Generic.List[string]]::new()
            while ($i -lt $lines.Count -and $lines[$i].Trim().StartsWith('>')) {
                $q = $lines[$i].Trim().Substring(1).TrimStart()
                $quoteLines.Add($q)
                $i++
            }
            $alertKind = 'note'
            $alertLabel = 'NOTE'
            if ($quoteLines.Count -gt 0 -and $quoteLines[0] -match '^\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]$') {
                $alertKind = $Matches[1].ToLowerInvariant()
                $alertLabel = $Matches[1]
                $quoteLines.RemoveAt(0)
            }
            $innerHtml = ($quoteLines | ForEach-Object {
                $qt = $_.Trim()
                if ($qt -match '^-\s+(.+)$') {
                    '<li>' + (Format-InlineMarkdown -Text $Matches[1] -DocsDir $docsDir -ImgPrefix $ImagePrefix) + '</li>'
                } else {
                    '<p>' + (Format-InlineMarkdown -Text $qt -DocsDir $docsDir -ImgPrefix $ImagePrefix) + '</p>'
                }
            }) -join "`n"
            if ($innerHtml -match '<li>') {
                $innerHtml = $innerHtml -replace '(?s)(<li>.*</li>)', '<ul>$1</ul>'
            }
            [void]$bodySb.AppendLine("<div class=`"alert alert-$alertKind`"><div class=`"alert-title`">$alertLabel</div>$innerHtml</div>")
            continue
        }

        # Markdown Table
        if ($trimmed.StartsWith('|') -and ($i + 1) -lt $lines.Count -and $lines[$i + 1].Trim() -match '^\|[\s:\-\|]+\|$') {
            $parseRow = {
                param([string]$rowLine)
                $r = $rowLine.Trim()
                if ($r.StartsWith('|')) { $r = $r.Substring(1) }
                if ($r.EndsWith('|')) { $r = $r.Substring(0, $r.Length - 1) }
                return @($r -split '\|' | ForEach-Object { $_.Trim() })
            }
            $headers = & $parseRow $trimmed
            $i += 2 # skip header + separator
            [void]$bodySb.AppendLine('<div class="table-wrap"><table><thead><tr>')
            foreach ($h in $headers) {
                [void]$bodySb.AppendLine('<th>' + (Format-InlineMarkdown -Text $h -DocsDir $docsDir -ImgPrefix $ImagePrefix) + '</th>')
            }
            [void]$bodySb.AppendLine('</tr></thead><tbody>')
            while ($i -lt $lines.Count -and $lines[$i].Trim().StartsWith('|')) {
                $cells = & $parseRow $lines[$i]
                [void]$bodySb.AppendLine('<tr>')
                foreach ($c in $cells) {
                    [void]$bodySb.AppendLine('<td>' + (Format-InlineMarkdown -Text $c -DocsDir $docsDir -ImgPrefix $ImagePrefix) + '</td>')
                }
                [void]$bodySb.AppendLine('</tr>')
                $i++
            }
            [void]$bodySb.AppendLine('</tbody></table></div>')
            continue
        }

        # Ordered or unordered list
        if ($trimmed -match '^(\d+\.|-)\s+(.+)$') {
            $isOrdered = $trimmed -match '^\d+\.\s+'
            $tag = if ($isOrdered) { 'ol' } else { 'ul' }
            [void]$bodySb.AppendLine("<$tag>")
            while ($i -lt $lines.Count) {
                $cur = $lines[$i]
                $curTrim = $cur.Trim()
                if ($curTrim -match '^(\d+\.|-)\s+(.+)$') {
                    $itemText = $Matches[2]
                    $subItems = [System.Collections.Generic.List[string]]::new()
                    $i++
                    while ($i -lt $lines.Count -and $lines[$i] -match '^\s{2,}-\s+(.+)$') {
                        $subItems.Add($Matches[1])
                        $i++
                    }
                    $liHtml = Format-InlineMarkdown -Text $itemText -DocsDir $docsDir -ImgPrefix $ImagePrefix
                    if ($subItems.Count -gt 0) {
                        $liHtml += '<ul>' + (($subItems | ForEach-Object {
                            '<li>' + (Format-InlineMarkdown -Text $_ -DocsDir $docsDir -ImgPrefix $ImagePrefix) + '</li>'
                        }) -join '') + '</ul>'
                    }
                    [void]$bodySb.AppendLine("<li>$liHtml</li>")
                } else {
                    break
                }
            }
            [void]$bodySb.AppendLine("</$tag>")
            continue
        }

        # Standalone image or paragraph
        $paraLines = [System.Collections.Generic.List[string]]::new()
        while ($i -lt $lines.Count) {
            $pt = $lines[$i].Trim()
            if ($pt -eq '' -or $pt -eq '---' -or $pt.StartsWith('#') -or $pt.StartsWith('```') -or
                $pt.StartsWith('>') -or $pt.StartsWith('|') -or $pt -match '^(\d+\.|-)\s+') {
                break
            }
            $paraLines.Add($pt)
            $i++
        }
        $paraRaw = ($paraLines -join ' ')
        $paraHtml = Format-InlineMarkdown -Text $paraRaw -DocsDir $docsDir -ImgPrefix $ImagePrefix
        if ($paraHtml -match '^<figure ') {
            [void]$bodySb.AppendLine($paraHtml)
        } else {
            [void]$bodySb.AppendLine("<p>$paraHtml</p>")
        }
    }

    $tocHtml = ($tocItems | ForEach-Object {
        $cls = if ($_.Level -eq 3) { 'toc-sub' } else { 'toc-main' }
        "<a class=`"$cls`" href=`"#$($_.Id)`">$($_.Text)</a>"
    }) -join "`n"

    $logoSrc = "${ImagePrefix}logo.svg"
    $html = @"
<!DOCTYPE html>
<html lang="en" data-theme="dark">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>$Title</title>
  <style>
    :root {
      --bg: #0f131c;
      --surface: #161c28;
      --surface-2: #1c2434;
      --border: #2a354b;
      --text: #eef2f7;
      --muted: #9aa6b8;
      --accent: #f0b849;
      --good: #34d399;
      --info: #60a5fa;
      --code-bg: #0b0e15;
    }
    [data-theme="light"] {
      --bg: #f4f6fa;
      --surface: #ffffff;
      --surface-2: #f8fafc;
      --border: #dbe3ef;
      --text: #0f172a;
      --muted: #475569;
      --accent: #2563eb;
      --good: #16a34a;
      --info: #0284c7;
      --code-bg: #eef2f7;
    }
    * { box-sizing: border-box; }
    html { scroll-behavior: smooth; }
    body {
      margin: 0;
      font-family: "Microsoft YaHei UI", "Segoe UI", system-ui, -apple-system, sans-serif;
      background: var(--bg);
      color: var(--text);
      line-height: 1.68;
    }
    .topbar {
      position: sticky;
      top: 0;
      z-index: 20;
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 12px 24px;
      background: var(--surface);
      border-bottom: 1px solid var(--border);
    }
    .brand {
      display: flex;
      align-items: center;
      gap: 12px;
      font-weight: 700;
      font-size: 16px;
    }
    .brand img { width: 32px; height: 32px; }
    .top-actions { display: flex; gap: 10px; align-items: center; }
    .pill-btn {
      display: inline-flex;
      align-items: center;
      padding: 6px 12px;
      border-radius: 8px;
      border: 1px solid var(--border);
      background: var(--surface-2);
      color: var(--text);
      text-decoration: none;
      font-size: 13px;
      cursor: pointer;
    }
    .pill-btn:hover { border-color: var(--accent); color: var(--accent); }
    .layout {
      max-width: 1260px;
      margin: 0 auto;
      display: grid;
      grid-template-columns: 270px minmax(0, 1fr);
      gap: 28px;
      padding: 24px;
    }
    .sidebar {
      position: sticky;
      top: 76px;
      align-self: start;
      max-height: calc(100vh - 96px);
      overflow-y: auto;
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: 12px;
      padding: 16px;
    }
    .sidebar-title {
      font-size: 13px;
      font-weight: 700;
      text-transform: uppercase;
      letter-spacing: 0.04em;
      color: var(--accent);
      margin-bottom: 10px;
    }
    .sidebar a {
      display: block;
      color: var(--muted);
      text-decoration: none;
      font-size: 13.5px;
      padding: 4px 8px;
      border-radius: 6px;
    }
    .sidebar a:hover { color: var(--text); background: var(--surface-2); }
    .sidebar a.toc-sub { padding-left: 20px; font-size: 12.5px; }
    .content {
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: 14px;
      padding: 32px 38px;
    }
    .hero-head {
      display: flex;
      align-items: center;
      gap: 16px;
      padding-bottom: 18px;
      border-bottom: 1px solid var(--border);
      margin-bottom: 22px;
    }
    .hero-head img { width: 56px; height: 56px; }
    .hero-head h1 { margin: 0; font-size: 26px; }
    .hero-head p { margin: 4px 0 0; color: var(--muted); }
    h2 { margin-top: 34px; padding-bottom: 8px; border-bottom: 1px solid var(--border); color: var(--accent); }
    h3 { margin-top: 22px; color: var(--text); }
    a { color: var(--info); }
    hr { border: 0; border-top: 1px solid var(--border); margin: 26px 0; }
    code {
      font-family: Consolas, "Cascadia Code", monospace;
      background: var(--code-bg);
      padding: 2px 6px;
      border-radius: 5px;
      font-size: 0.9em;
    }
    pre {
      background: var(--code-bg);
      border: 1px solid var(--border);
      border-radius: 10px;
      padding: 14px 16px;
      overflow-x: auto;
    }
    pre code { background: transparent; padding: 0; }
    kbd {
      display: inline-block;
      padding: 1px 6px;
      font-size: 12px;
      font-family: Consolas, monospace;
      background: var(--surface-2);
      border: 1px solid var(--border);
      border-radius: 5px;
      box-shadow: inset 0 -1px 0 var(--border);
    }
    .doc-figure {
      margin: 18px 0;
      text-align: center;
    }
    .doc-figure img {
      max-width: 100%;
      border-radius: 10px;
      border: 1px solid var(--border);
      cursor: zoom-in;
      box-shadow: 0 8px 24px rgba(0,0,0,0.28);
    }
    .doc-figure figcaption {
      margin-top: 8px;
      font-size: 12.5px;
      color: var(--muted);
    }
    .table-wrap { overflow-x: auto; margin: 14px 0; }
    table { width: 100%; border-collapse: collapse; font-size: 14px; }
    th, td {
      border: 1px solid var(--border);
      padding: 9px 12px;
      text-align: left;
      vertical-align: top;
    }
    th { background: var(--surface-2); font-weight: 600; }
    .alert {
      border-radius: 10px;
      padding: 12px 16px;
      margin: 16px 0;
      border-left: 4px solid var(--info);
      background: var(--surface-2);
    }
    .alert-important { border-left-color: var(--accent); }
    .alert-tip { border-left-color: var(--good); }
    .alert-warning, .alert-caution { border-left-color: #f87171; }
    .alert-title { font-weight: 700; font-size: 12px; letter-spacing: 0.05em; margin-bottom: 4px; color: var(--accent); }
    .alert p:last-child, .alert ul:last-child { margin-bottom: 0; }
    #lightbox {
      display: none;
      position: fixed;
      inset: 0;
      z-index: 99;
      background: rgba(0, 0, 0, 0.86);
      align-items: center;
      justify-content: center;
      padding: 24px;
      cursor: zoom-out;
    }
    #lightbox img { max-width: 96vw; max-height: 94vh; border-radius: 10px; }
    @media (max-width: 920px) {
      .layout { grid-template-columns: 1fr; padding: 14px; }
      .sidebar { position: static; max-height: none; }
      .content { padding: 20px; }
    }
  </style>
</head>
<body>
  <header class="topbar">
    <div class="brand">
      <img src="$logoSrc" alt="EQL Tracker" />
      <span>$Title</span>
    </div>
    <div class="top-actions">
      <a class="pill-btn" href="$OtherLangHref">$OtherLangLabel</a>
      <button class="pill-btn" type="button" onclick="toggleTheme()">$ThemeBtnLabel</button>
    </div>
  </header>

  <div class="layout">
    <aside class="sidebar">
      <div class="sidebar-title">$TocTitle</div>
      $tocHtml
    </aside>
    <main class="content">
      <div class="hero-head">
        <img src="$logoSrc" alt="EQL Tracker" />
        <div>
          <h1>$Title</h1>
          <p>$Subtitle</p>
        </div>
      </div>
      $($bodySb.ToString())
    </main>
  </div>

  <div id="lightbox" onclick="this.style.display='none'">
    <img id="lightbox-img" src="" alt="" />
  </div>

  <script>
    function toggleTheme() {
      const root = document.documentElement;
      root.dataset.theme = root.dataset.theme === 'dark' ? 'light' : 'dark';
    }
    function openLightbox(img) {
      const lb = document.getElementById('lightbox');
      document.getElementById('lightbox-img').src = img.src;
      lb.style.display = 'flex';
    }
  </script>
</body>
</html>
"@

    Set-Content -LiteralPath $HtmlPath -Value $html -Encoding UTF8
}

$docsRoot = Join-Path $RepoRoot 'docs'
$zhMd = Join-Path $docsRoot 'USER_GUIDE.zh-CN.md'
$enMd = Join-Path $docsRoot 'USER_GUIDE.en.md'

if (-not (Test-Path -LiteralPath $zhMd)) { throw "Missing $zhMd" }
if (-not (Test-Path -LiteralPath $enMd)) { throw "Missing $enMd" }

Convert-MarkdownToManualHtml `
    -MdPath $zhMd `
    -HtmlPath (Join-Path $OutputDir '使用说明书.html') `
    -Title 'EQL Tracker 使用说明书' `
    -Subtitle '面向 EverQuest Legends 玩家的轻量级只读雷达悬浮窗与实时小地图指南' `
    -OtherLangLabel 'English' `
    -OtherLangHref 'User_Guide.html' `
    -TocTitle '目录导航' `
    -ThemeBtnLabel '浅色 / 深色' `
    -ImagePrefix $ImagePrefix

Convert-MarkdownToManualHtml `
    -MdPath $enMd `
    -HtmlPath (Join-Path $OutputDir 'User_Guide.html') `
    -Title 'EQL Tracker User Guide' `
    -Subtitle 'Strictly read-only radar overlay &amp; real-time mini-map manual for EverQuest Legends' `
    -OtherLangLabel '简体中文' `
    -OtherLangHref '使用说明书.html' `
    -TocTitle 'Contents' `
    -ThemeBtnLabel 'Light / Dark' `
    -ImagePrefix $ImagePrefix

Write-Host "Generated offline HTML manuals in $OutputDir" -ForegroundColor Green
