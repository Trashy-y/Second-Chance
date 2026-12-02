# Renders stage models from the model scan (v0.7.149) as shaded 3D views.
#   .\Tools\render-models.ps1 -Out sheet.png [-Only rootjungle,golemplains] [-Tile 320] [-Obj]
# -Obj also writes a Wavefront .obj beside each .scmodel (for Blender).
# Colour: grey-blue = exact mesh, tan = exact box/sphere/capsule,
# green = visible model stand-in, orange = rebuilt from rays.
param([Parameter(Mandatory)][string]$Out, [string[]]$Only = @(), [int]$Tile = 320, [int]$Cols = 6, [switch]$Obj,
      [string]$Dir = 'C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx\cache\SecondChance\Models')
$ErrorActionPreference = 'Stop'
$src = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\SecondChance\StageModel.cs'))
$src += @'
namespace SecondChance.Tools {
public static class ModelView {
  public static string Stats;
  public static void ToObj(string path, string objPath) {
    var m = SecondChance.StageModel.Read(System.IO.File.OpenRead(path));
    using (var w = new System.IO.StreamWriter(objPath)) m.WriteObj(w);
  }
  // Orthographic view from the south-west, 40 degrees down; z-buffered, lit.
  public static int[] Render(string path, int size) {
    SecondChance.StageModel m;
    using (var f = System.IO.File.OpenRead(path)) m = SecondChance.StageModel.Read(f);
    var px = new int[size * size]; for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xFF101216);
    if (m == null || m.TriangleCount == 0) { Stats = "unreadable or empty"; return px; }
    double yaw = System.Math.PI / 4, pitch = 40 * System.Math.PI / 180;
    double cy = System.Math.Cos(yaw), sy = System.Math.Sin(yaw), cp = System.Math.Cos(pitch), sp = System.Math.Sin(pitch);
    int nv = m.VertexCount; var sx = new double[nv]; var syv = new double[nv]; var sz = new double[nv];
    // Robust framing: 1st..99th percentile of vertices.
    var xs = new System.Collections.Generic.List<double>(); var ys = new System.Collections.Generic.List<double>();
    for (int i = 0; i < nv; i++) {
      double x = m.Vertices[i*3], y = m.Vertices[i*3+1], z = m.Vertices[i*3+2];
      double rx = x * cy - z * sy, rz = x * sy + z * cy;          // yaw
      sx[i] = rx; syv[i] = y * cp - rz * sp; sz[i] = y * sp + rz * cp; // pitch: screen up, depth toward viewer
      xs.Add(sx[i]); ys.Add(syv[i]);
    }
    xs.Sort(); ys.Sort();
    double x0 = xs[(int)(nv*0.005)], x1 = xs[(int)(nv*0.995)], y0 = ys[(int)(nv*0.005)], y1 = ys[(int)(nv*0.995)];
    double scale = (size - 10) / System.Math.Max(x1 - x0, y1 - y0), ox = (size - (x1 - x0) * scale) / 2, oy = (size - (y1 - y0) * scale) / 2;
    var zb = new double[size * size]; for (int i = 0; i < zb.Length; i++) zb[i] = double.NegativeInfinity;
    double lx = -0.4, ly = 0.8, lz = 0.45, ll = System.Math.Sqrt(lx*lx+ly*ly+lz*lz); lx/=ll; ly/=ll; lz/=ll;
    int[] colours = { 0x9FB4C8, 0xD8B98A, 0x8FCB8F, 0xE89A5A };
    foreach (var part in m.Parts) {
      int col = colours[(int)part.Kind & 3];
      for (int t = part.FirstIndex; t < part.FirstIndex + part.IndexCount; t += 3) {
        int a = m.Indices[t], b = m.Indices[t+1], c = m.Indices[t+2];
        // World normal for lighting (two-sided).
        double ax = m.Vertices[a*3], ay = m.Vertices[a*3+1], az = m.Vertices[a*3+2];
        double ux = m.Vertices[b*3]-ax, uy = m.Vertices[b*3+1]-ay, uz = m.Vertices[b*3+2]-az;
        double vx = m.Vertices[c*3]-ax, vy = m.Vertices[c*3+1]-ay, vz = m.Vertices[c*3+2]-az;
        double nx = uy*vz-uz*vy, ny = uz*vx-ux*vz, nz = ux*vy-uy*vx, nl = System.Math.Sqrt(nx*nx+ny*ny+nz*nz);
        if (nl < 1e-12) continue;
        double lit = System.Math.Abs((nx*lx+ny*ly+nz*lz)/nl);
        double shade = 0.28 + 0.72 * lit;
        int r = (int)(((col>>16)&255)*shade), g = (int)(((col>>8)&255)*shade), bl = (int)((col&255)*shade);
        int rgb = unchecked((int)0xFF000000) | (System.Math.Min(255,r)<<16) | (System.Math.Min(255,g)<<8) | System.Math.Min(255,bl);
        double pax = ox + (sx[a]-x0)*scale, pay = size - (oy + (syv[a]-y0)*scale);
        double pbx = ox + (sx[b]-x0)*scale, pby = size - (oy + (syv[b]-y0)*scale);
        double pcx = ox + (sx[c]-x0)*scale, pcy = size - (oy + (syv[c]-y0)*scale);
        int minx = System.Math.Max(0,(int)System.Math.Floor(System.Math.Min(pax,System.Math.Min(pbx,pcx))));
        int maxx = System.Math.Min(size-1,(int)System.Math.Ceiling(System.Math.Max(pax,System.Math.Max(pbx,pcx))));
        int miny = System.Math.Max(0,(int)System.Math.Floor(System.Math.Min(pay,System.Math.Min(pby,pcy))));
        int maxy = System.Math.Min(size-1,(int)System.Math.Ceiling(System.Math.Max(pay,System.Math.Max(pby,pcy))));
        double area = (pbx-pax)*(pcy-pay)-(pby-pay)*(pcx-pax);
        if (System.Math.Abs(area) < 1e-9) {
          // Sub-pixel triangle: plot its first corner.
          int qx = (int)pax, qy = (int)pay;
          if (qx>=0&&qy>=0&&qx<size&&qy<size&&sz[a]>zb[qy*size+qx]) { zb[qy*size+qx]=sz[a]; px[qy*size+qx]=rgb; }
          continue;
        }
        for (int y = miny; y <= maxy; y++) for (int x = minx; x <= maxx; x++) {
          double qx = x + 0.5, qy = y + 0.5;
          double w0 = ((pbx-qx)*(pcy-qy)-(pby-qy)*(pcx-qx))/area, w1 = ((pcx-qx)*(pay-qy)-(pcy-qy)*(pax-qx))/area, w2 = 1-w0-w1;
          if (w0 < -1e-6 || w1 < -1e-6 || w2 < -1e-6) continue;
          double d = w0*sz[a]+w1*sz[b]+w2*sz[c]; int k = y*size+x;
          if (d > zb[k]) { zb[k] = d; px[k] = rgb; }
        }
      }
    }
    var kinds = new int[4]; foreach (var p in m.Parts) kinds[(int)p.Kind & 3] += p.IndexCount / 3;
    Stats = m.TriangleCount + " tris (mesh " + kinds[0] + ", shape " + kinds[1] + ", visual " + kinds[2] + ", probe " + kinds[3] + ")";
    return px;
  }
}}
'@
if (-not ('SecondChance.Tools.ModelView' -as [type])) { Add-Type -TypeDefinition $src -Language CSharp -ReferencedAssemblies System.Collections, System.Runtime, System.IO, System.Text.Encoding.Extensions, System.Runtime.Extensions }
Add-Type -AssemblyName System.Drawing
$files = Get-ChildItem $Dir -Filter *.scmodel | Where-Object { $Only.Count -eq 0 -or $Only -contains $_.BaseName } | Sort-Object Name
if (-not $files) { throw "no .scmodel files in $Dir" }
$cols = [Math]::Min($Cols, $files.Count); $rows = [Math]::Ceiling($files.Count / $cols); $label = 34
$sheet = New-Object System.Drawing.Bitmap ($cols * $Tile), ($rows * ($Tile + $label))
$g = [System.Drawing.Graphics]::FromImage($sheet); $g.Clear([System.Drawing.Color]::FromArgb(8, 9, 12))
$font = New-Object System.Drawing.Font 'Segoe UI', 9; $small = New-Object System.Drawing.Font 'Segoe UI', 7.5
$i = 0
foreach ($f in $files) {
    $sz = $Tile - 4
    $px = [SecondChance.Tools.ModelView]::Render($f.FullName, $sz)
    $bmp = New-Object System.Drawing.Bitmap $sz, $sz
    $bd = $bmp.LockBits((New-Object System.Drawing.Rectangle 0, 0, $sz, $sz), 'WriteOnly', 'Format32bppArgb')
    [Runtime.InteropServices.Marshal]::Copy($px, 0, $bd.Scan0, $px.Length); $bmp.UnlockBits($bd)
    $x = ($i % $cols) * $Tile; $y = [Math]::Floor($i / $cols) * ($Tile + $label)
    $g.DrawImage($bmp, $x + 2, $y + 2); $bmp.Dispose()
    $g.DrawString($f.BaseName, $font, [System.Drawing.Brushes]::Gainsboro, $x + 4, $y + $Tile - 1)
    $g.DrawString([SecondChance.Tools.ModelView]::Stats, $small, [System.Drawing.Brushes]::Gray, $x + 4, $y + $Tile + 15)
    if ($Obj) { [SecondChance.Tools.ModelView]::ToObj($f.FullName, [IO.Path]::ChangeExtension($f.FullName, '.obj')) }
    $i++
}
$sheet.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); "$i models -> $Out"
