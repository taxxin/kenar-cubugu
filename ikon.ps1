# app.ico uretir: kenara yaslanmis cubuk ve uc simge
Add-Type -A System.Drawing
$pngs = foreach($s in 16,32,48,256){
  $b=New-Object Drawing.Bitmap $s,$s; $g=[Drawing.Graphics]::FromImage($b); $g.SmoothingMode='AntiAlias'
  $u=$s/16.0
  $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255,37,99,175))),0,[single](1*$u),[single](16*$u),[single](14*$u))
  $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255,24,28,36))),[single](9*$u),[single](1*$u),[single](7*$u),[single](14*$u))
  $i=0; foreach($c in 'Gold','Tomato','MediumSpringGreen'){ $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::$c)),[single](11*$u),[single]((3+$i*4)*$u),[single](3*$u),[single](2.6*$u)); $i++ }
  $m=New-Object IO.MemoryStream; $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); ,@($s,$m.ToArray())
}
$o=New-Object IO.MemoryStream; $w=New-Object IO.BinaryWriter $o
$w.Write([int16]0);$w.Write([int16]1);$w.Write([int16]$pngs.Count); $off=6+16*$pngs.Count
foreach($p in $pngs){ $d=[byte]($p[0] % 256); $w.Write($d);$w.Write($d);$w.Write([int16]0);$w.Write([int16]1);$w.Write([int16]32);$w.Write([int]$p[1].Length);$w.Write([int]$off);$off+=$p[1].Length }
foreach($p in $pngs){ $w.Write([byte[]]$p[1]) }
[IO.File]::WriteAllBytes("$PSScriptRoot\app.ico",$o.ToArray())
