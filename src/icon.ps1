Add-Type -AssemblyName System.Drawing
$frames=@()
foreach($n in 16,24,32,48,64,128,256){
    $bmp=[System.Drawing.Bitmap]::new($n,$n)
    $g=[System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform($n/128,$n/128)
    $round=New-Object System.Drawing.Drawing2D.GraphicsPath
    $round.AddArc(2,2,48,48,180,90);$round.AddArc(78,2,48,48,270,90);$round.AddArc(78,78,48,48,0,90);$round.AddArc(2,78,48,48,90,90);$round.CloseFigure()
    $g.FillPath([System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#112347')),$round)
    foreach($i in 2,1,0){
        $a=16+$i*21
        $points=[System.Drawing.Point[]]@([System.Drawing.Point]::new(17,($a+24)),[System.Drawing.Point]::new(64,$a),[System.Drawing.Point]::new(111,($a+24)),[System.Drawing.Point]::new(64,($a+48)))
        $f=[System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml(@('#79E5FF','#468DFF','#3D5FFF')[$i]))
        $g.FillPolygon($f,$points)
        $f.Dispose()
    }
    $stream=[IO.MemoryStream]::new()
    $bmp.Save($stream,[System.Drawing.Imaging.ImageFormat]::Png)
    $frames+=@([pscustomobject]@{sz=$n;bytes=$stream.ToArray()})
    $g.Dispose();$bmp.Dispose();$stream.Dispose()
}
$writer=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\YunZhan.ico"))
$writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$frames.Count)
$pos=6+16*$frames.Count
foreach ($item in $frames) {
    $writer.Write([byte]($item.sz%256));$writer.Write([byte]($item.sz%256));$writer.Write([uint16]0)
    $writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([int]$item.bytes.Length);$writer.Write([int]$pos);$pos+=$item.bytes.Length
}
foreach($item in $frames){$writer.Write([byte[]]$item.bytes)}
$writer.Close()
