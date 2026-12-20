# Original code-drawn brand mark; no external assets or fonts are embedded.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$assets=Join-Path (Split-Path $PSScriptRoot -Parent) 'src/Studio.Desktop/Assets'
[IO.Directory]::CreateDirectory($assets)|Out-Null
function Brush([string]$hex){[Windows.Media.BrushConverter]::new().ConvertFromString($hex)}
$iconSizes=@(16,24,32,48,64,128,256)
$images=@()
foreach($size in $iconSizes){
    $visual=[Windows.Media.DrawingVisual]::new();$dc=$visual.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size/256.0,$size/256.0))
    $dc.DrawRoundedRectangle((Brush '#101722'),$null,[Windows.Rect]::new(0,0,256,256),46,46)
    $pen=[Windows.Media.Pen]::new((Brush '#E5ECF5'),11);$pen.StartLineCap='Round';$pen.EndLineCap='Round';$pen.LineJoin='Round'
    $dc.DrawGeometry($null,$pen,[Windows.Media.Geometry]::Parse('M62,176 L62,91 128,52 194,91 194,176 128,215 62,176 M62,91 L128,130 194,91 M128,130 L128,215'))
    $accent=[Windows.Media.Pen]::new((Brush '#39C6B5'),12);$accent.StartLineCap='Round';$accent.EndLineCap='Round'
    $dc.DrawGeometry($null,$accent,[Windows.Media.Geometry]::Parse('M62,176 L128,137 194,176'))
    $dc.Pop();$dc.Close()
    $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32);$bitmap.Render($visual)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new();$encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap));$stream=[IO.MemoryStream]::new();$encoder.Save($stream)
    $bytes=$stream.ToArray();$stream.Dispose();$images+=,[pscustomobject]@{Size=$size;Bytes=$bytes}
    if($size -eq 256){[IO.File]::WriteAllBytes((Join-Path $assets 'Studio.png'),$bytes)}
}
$file=[IO.File]::Create((Join-Path $assets 'Studio.ico'));$writer=[IO.BinaryWriter]::new($file)
try{
    $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$images.Count)
    $offset=6+16*$images.Count
    foreach($image in $images){$dimension=if($image.Size -eq 256){0}else{$image.Size};$writer.Write([byte]$dimension);$writer.Write([byte]$dimension);$writer.Write([byte]0);$writer.Write([byte]0);$writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([uint32]$image.Bytes.Length);$writer.Write([uint32]$offset);$offset+=$image.Bytes.Length}
    foreach($image in $images){$writer.Write([byte[]]$image.Bytes)}
}finally{$writer.Dispose();$file.Dispose()}
Write-Output "Generated original Studio PNG and multi-size ICO: $assets"
