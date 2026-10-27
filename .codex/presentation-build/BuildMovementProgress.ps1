$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$outputRoot = Join-Path $projectRoot 'ProjectReports'
$previewRoot = Join-Path $PSScriptRoot 'previews'
$draftPath = Join-Path $PSScriptRoot '角色移动功能阶段进度.draft.pptx'
$characterRoot = Join-Path $projectRoot 'Assets\Assets\Character'

New-Item -ItemType Directory -Force -Path $outputRoot, $previewRoot | Out-Null

function Convert-HexToOfficeRgb([string]$hex) {
    $value = $hex.TrimStart('#')
    $red = [Convert]::ToInt32($value.Substring(0, 2), 16)
    $green = [Convert]::ToInt32($value.Substring(2, 2), 16)
    $blue = [Convert]::ToInt32($value.Substring(4, 2), 16)
    return [int]($red + ($green -shl 8) + ($blue -shl 16))
}

function Add-Text($slide, [string]$text, [double]$x, [double]$y, [double]$w, [double]$h,
                  [double]$size, [string]$color, [bool]$bold = $false,
                  [int]$alignment = 1, [string]$font = 'Microsoft YaHei') {
    $shape = $slide.Shapes.AddTextbox(1, [single]$x, [single]$y, [single]$w, [single]$h)
    $shape.Fill.Visible = $false
    $shape.Line.Visible = $false
    $shape.TextFrame.MarginLeft = 0
    $shape.TextFrame.MarginRight = 0
    $shape.TextFrame.MarginTop = 0
    $shape.TextFrame.MarginBottom = 0
    $shape.TextFrame.WordWrap = $true
    $shape.TextFrame.AutoSize = 0
    $shape.TextFrame.TextRange.Text = $text
    $shape.TextFrame.TextRange.Font.Name = $font
    $shape.TextFrame.TextRange.Font.NameFarEast = 'Microsoft YaHei'
    $shape.TextFrame.TextRange.Font.Size = [single]$size
    $shape.TextFrame.TextRange.Font.Bold = $bold
    $shape.TextFrame.TextRange.Font.Color.RGB = Convert-HexToOfficeRgb $color
    $shape.TextFrame.TextRange.ParagraphFormat.Alignment = $alignment
    return $shape
}

function Add-Rect($slide, [double]$x, [double]$y, [double]$w, [double]$h,
                  [string]$fill, [string]$line = '', [double]$lineWidth = 1,
                  [int]$shapeType = 1) {
    $shape = $slide.Shapes.AddShape($shapeType, [single]$x, [single]$y, [single]$w, [single]$h)
    $shape.Fill.ForeColor.RGB = Convert-HexToOfficeRgb $fill
    if ([string]::IsNullOrWhiteSpace($line)) {
        $shape.Line.Visible = $false
    } else {
        $shape.Line.Visible = $true
        $shape.Line.ForeColor.RGB = Convert-HexToOfficeRgb $line
        $shape.Line.Weight = [single]$lineWidth
    }
    return $shape
}

function Add-Line($slide, [double]$x1, [double]$y1, [double]$x2, [double]$y2,
                  [string]$color, [double]$weight = 2, [bool]$arrow = $false) {
    $shape = $slide.Shapes.AddShape(9, [single]$x1, [single]$y1,
        [single]($x2 - $x1), [single]($y2 - $y1))
    $shape.Fill.Visible = $false
    $shape.Line.Visible = $true
    $shape.Line.ForeColor.RGB = Convert-HexToOfficeRgb $color
    $shape.Line.Weight = [single]$weight
    if ($arrow) { $shape.Line.EndArrowheadStyle = 2 }
    return $shape
}

function Add-Keycap($slide, [string]$label, [double]$x, [double]$y,
                    [string]$fill = '#182235', [string]$textColor = '#FFFFFF') {
    $shape = Add-Rect $slide $x $y 64 56 $fill '' 0 5
    $shape.TextFrame.MarginLeft = 0
    $shape.TextFrame.MarginRight = 0
    $shape.TextFrame.MarginTop = 0
    $shape.TextFrame.MarginBottom = 0
    $shape.TextFrame.VerticalAnchor = 3
    $shape.TextFrame.TextRange.Text = $label
    $shape.TextFrame.TextRange.Font.Name = 'Microsoft YaHei'
    $shape.TextFrame.TextRange.Font.NameFarEast = 'Microsoft YaHei'
    $shape.TextFrame.TextRange.Font.Size = 22
    $shape.TextFrame.TextRange.Font.Bold = $true
    $shape.TextFrame.TextRange.Font.Color.RGB = Convert-HexToOfficeRgb $textColor
    $shape.TextFrame.TextRange.ParagraphFormat.Alignment = 2
    return $shape
}

function Add-ImageContained($slide, [string]$path, [double]$x, [double]$y,
                            [double]$boxWidth, [double]$boxHeight) {
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing project image: $path" }
    $image = [System.Drawing.Image]::FromFile($path)
    try {
        $ratio = $image.Width / [double]$image.Height
        $width = [Math]::Min($boxWidth, $boxHeight * $ratio)
        $height = $width / $ratio
    } finally {
        $image.Dispose()
    }
    $left = $x + (($boxWidth - $width) / 2)
    $top = $y + (($boxHeight - $height) / 2)
    return $slide.Shapes.AddPicture($path, $false, $true,
        [single]$left, [single]$top, [single]$width, [single]$height)
}

function Set-SlideBackground($slide, [string]$color) {
    $slide.FollowMasterBackground = $false
    $slide.Background.Fill.ForeColor.RGB = Convert-HexToOfficeRgb $color
}

function Add-SlideTitle($slide, [string]$title, [string]$subtitle = '') {
    [void](Add-Text $slide $title 64 36 835 48 31 '#182235' $true)
    Add-Rect $slide 64 97 56 4 '#F2B84B'
    if ($subtitle) { [void](Add-Text $slide $subtitle 64 112 830 36 17 '#566273') }
}

function Add-Footer($slide, [int]$pageNumber) {
    Add-Line $slide 64 496 896 496 '#D7DDE3' 1
    [void](Add-Text $slide '实现依据：Assets/Assets/Scripts/Player.cs' 64 505 620 18 9 '#7B8491')
    [void](Add-Text $slide ('{0:D2} / 06' -f $pageNumber) 835 503 61 20 10 '#7B8491' $false 2)
}

function Add-BlankSlide($presentation, [string]$background) {
    $slide = $presentation.Slides.Add($presentation.Slides.Count + 1, 12)
    Set-SlideBackground $slide $background
    return $slide
}

$app = $null
$presentation = $null
try {
    $app = New-Object -ComObject PowerPoint.Application
    $app.Visible = 0
    $presentation = $app.Presentations.Add()
    $presentation.PageSetup.SlideWidth = 960
    $presentation.PageSetup.SlideHeight = 540

    # 1. Cover
    $slide = Add-BlankSlide $presentation '#111A29'
    Add-Rect $slide 64 96 6 94 '#F2B84B'
    [void](Add-Text $slide '角色移动系统进度' 91 96 455 66 39 '#F7F5F0' $true)
    [void](Add-Text $slide '基础移动 · 方向优先级\n跳跃预输入 · 土狼时间' 91 180 440 78 21 '#CFD7E1')
    [void](Add-Text $slide 'Unity 2D Player Controller  /  Legacy Input' 91 332 470 28 15 '#9AA8B8')
    Add-ImageContained $slide (Join-Path $characterRoot 'Idle\Idle-Sheet.png') 575 143 320 150
    Add-Rect $slide 91 407 265 2 '#344154'
    [void](Add-Text $slide '阶段进度汇报' 91 425 270 24 13 '#9AA8B8')

    # 2. Base movement and input
    $slide = Add-BlankSlide $presentation '#F7F5F0'
    Add-SlideTitle $slide '基础移动与按键输入' '旧输入系统读取方向键，再交给 Rigidbody2D 更新横向速度'
    [void](Add-Text $slide '左右移动' 64 166 220 25 14 '#A66E16' $true)
    [void](Add-Text $slide 'A / D' 64 201 205 44 29 '#182235' $true)
    [void](Add-Text $slide '← / →' 64 249 205 36 21 '#566273')
    [void](Add-Text $slide '支持 W / ↑，以及 Input Manager 中的 Jump 按钮。' 64 309 400 58 17 '#566273')
    [void](Add-Text $slide '5' 570 157 130 82 63 '#182235' $true)
    [void](Add-Text $slide 'moveSpeed' 574 239 190 28 17 '#566273' $true)
    Add-ImageContained $slide (Join-Path $characterRoot 'Run\Run-Sheet.png') 540 278 340 82
    [void](Add-Text $slide 'Rigidbody2D 横向运动' 573 363 260 26 15 '#566273')
    Add-Rect $slide 64 416 832 53 '#E5F1EE' '' 0 5
    [void](Add-Text $slide 'FixedUpdate：  velocity.x = horizontalInput × moveSpeed' 84 428 790 28 18 '#183F3A' $true)
    Add-Footer $slide 2

    # 3. Last pressed direction wins
    $slide = Add-BlankSlide $presentation '#F7F5F0'
    Add-SlideTitle $slide 'A / D 同按时，后按方向优先' '同时持有左右键时不再对冲归零，方向由最近按下的键决定'
    Add-Line $slide 150 228 808 228 '#BBC4CD' 2 $true
    Add-Keycap $slide 'A' 120 179 '#182235' '#FFFFFF'
    Add-Keycap $slide 'D' 430 179 '#F2B84B' '#182235'
    Add-Keycap $slide 'A' 740 179 '#182235' '#FFFFFF'
    [void](Add-Text $slide '按住 A' 98 257 110 27 16 '#566273' $false 2)
    [void](Add-Text $slide '向左移动' 91 289 125 30 18 '#182235' $true 2)
    [void](Add-Text $slide 'A 持续按住，再按 D' 380 257 170 27 16 '#566273' $false 2)
    [void](Add-Text $slide 'D 后按 → 向右' 379 289 176 30 18 '#A66E16' $true 2)
    [void](Add-Text $slide '松开 D，A 仍按住' 686 257 176 27 16 '#566273' $false 2)
    [void](Add-Text $slide '恢复向左移动' 686 289 176 30 18 '#182235' $true 2)
    Add-Line $slide 64 356 896 356 '#D7DDE3' 1
    [void](Add-Text $slide 'leftPressed  →  -1' 88 382 225 28 17 '#566273' $false 1 'Consolas')
    [void](Add-Text $slide 'rightPressed  →  +1' 365 382 250 28 17 '#566273' $false 1 'Consolas')
    [void](Add-Text $slide '双键按住  →  lastPressedHorizontalDirection' 630 382 266 48 15 '#183F3A' $true 1 'Consolas')
    Add-Footer $slide 3

    # 4. Jump pre-input buffer
    $slide = Add-BlankSlide $presentation '#F7F5F0'
    Add-SlideTitle $slide '跳跃动作预输入' '提前按下跳跃，接地后仍在有效窗口内就会执行起跳'
    [void](Add-Text $slide '0.15 s' 64 168 250 70 46 '#182235' $true)
    [void](Add-Text $slide 'jumpPreinput 的保留时长' 66 242 315 30 17 '#566273')
    [void](Add-Text $slide 'Update 中倒计时；FixedUpdate 在有效预输入与接地窗口重合时起跳。' 64 300 405 60 18 '#182235')
    [void](Add-Text $slide 'jumpConsumed 防止一次接地周期重复触发。' 64 379 410 36 16 '#566273')
    Add-ImageContained $slide (Join-Path $characterRoot 'Jump-Start\Jump-Start-Sheet.png') 515 157 360 130
    [void](Add-Text $slide 'Jump-Start 动作' 596 286 205 24 14 '#7B8491' $false 2)
    Add-Rect $slide 110 435 600 18 '#F5DDA9' '' 0 5
    Add-Line $slide 110 411 110 469 '#A66E16' 2
    Add-Line $slide 480 411 480 469 '#183F3A' 2
    Add-Line $slide 710 411 710 469 '#A9B2BC' 2
    [void](Add-Text $slide '按下跳跃' 78 464 115 22 14 '#566273' $false 2)
    [void](Add-Text $slide '落地后触发' 422 464 125 22 14 '#183F3A' $true 2)
    [void](Add-Text $slide '0.15 s 到期' 652 464 120 22 14 '#566273' $false 2)
    Add-Footer $slide 4

    # 5. Coyote time
    $slide = Add-BlankSlide $presentation '#F7F5F0'
    Add-SlideTitle $slide '土狼时间' '离开平台边缘后，短暂保留一次跳跃机会'
    [void](Add-Text $slide '0.10 s' 64 168 250 70 46 '#182235' $true)
    [void](Add-Text $slide 'groundLeaveTimer 的宽限时长' 66 242 350 30 17 '#566273')
    [void](Add-Text $slide '接地时持续刷新倒计时；离地后递减。倒计时未归零且尚有跳跃输入时，仍可起跳。' 64 301 420 75 18 '#182235')
    Add-ImageContained $slide (Join-Path $characterRoot 'Jumlp-All\Jump-All-Sheet.png') 522 145 355 155
    [void](Add-Text $slide '离地宽限起跳使用 JumpAll 动作触发' 516 304 370 25 15 '#566273' $false 2)
    Add-Line $slide 112 409 820 409 '#BBC4CD' 2 $true
    Add-Rect $slide 330 397 220 24 '#B8E3D8' '' 0 5
    Add-Line $slide 330 385 330 438 '#183F3A' 2
    Add-Line $slide 550 385 550 438 '#183F3A' 2
    [void](Add-Text $slide '踏空 / 离开边缘' 252 444 180 22 14 '#566273' $false 2)
    [void](Add-Text $slide '0.10 s 内仍能起跳' 483 444 205 22 14 '#183F3A' $true 2)
    Add-Footer $slide 5

    # 6. Timing and parameters
    $slide = Add-BlankSlide $presentation '#F7F5F0'
    Add-SlideTitle $slide '执行顺序与当前参数' 'Update 采集输入，FixedUpdate 处理物理运动与跳跃时机'
    Add-Rect $slide 70 170 290 120 '#E8EDF1' '' 0 5
    [void](Add-Text $slide 'Update' 94 190 240 35 24 '#182235' $true)
    [void](Add-Text $slide '读取方向键 / Jump\n更新接地状态与时间窗口' 94 232 245 48 16 '#566273')
    Add-Line $slide 380 230 560 230 '#A66E16' 3 $true
    Add-Rect $slide 585 170 300 120 '#E5F1EE' '' 0 5
    [void](Add-Text $slide 'FixedUpdate' 610 190 250 35 24 '#183F3A' $true)
    [void](Add-Text $slide '写入水平速度\n有效窗口重合时执行跳跃' 610 232 250 48 16 '#566273')
    Add-Line $slide 64 333 896 333 '#D7DDE3' 1
    [void](Add-Text $slide '5' 90 356 110 58 36 '#182235' $true)
    [void](Add-Text $slide 'moveSpeed' 91 415 150 22 15 '#566273')
    Add-Line $slide 282 354 282 455 '#D7DDE3' 1
    [void](Add-Text $slide '8' 318 356 110 58 36 '#182235' $true)
    [void](Add-Text $slide 'jumpForce' 319 415 150 22 15 '#566273')
    Add-Line $slide 510 354 510 455 '#D7DDE3' 1
    [void](Add-Text $slide '0.15 s' 545 356 150 58 31 '#A66E16' $true)
    [void](Add-Text $slide '跳跃预输入' 546 415 150 22 15 '#566273')
    Add-Line $slide 735 354 735 455 '#D7DDE3' 1
    [void](Add-Text $slide '0.10 s' 765 356 130 58 31 '#183F3A' $true)
    [void](Add-Text $slide '土狼时间' 766 415 130 22 15 '#566273')
    Add-Footer $slide 6

    $presentation.SaveAs($draftPath, 24)
    for ($index = 1; $index -le $presentation.Slides.Count; $index++) {
        $previewPath = Join-Path $previewRoot ('slide-{0:D2}.png' -f $index)
        $presentation.Slides.Item($index).Export($previewPath, 'PNG', 1280, 720)
    }
    Write-Output ("Draft created: " + $draftPath)
    Write-Output ("Rendered slides: " + $presentation.Slides.Count)
} finally {
    if ($presentation -ne $null) { $presentation.Close() }
    if ($app -ne $null) {
        $app.Quit()
        [void][System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($app)
    }
}
