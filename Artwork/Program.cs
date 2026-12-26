using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
var sizes=new[]{16,20,24,32,40,48,64,96,128,256};
var images=new List<byte[]>();
foreach(int size in sizes){
 using Bitmap bitmap=new(size,size);
 using var g=Graphics.FromImage(bitmap);
 g.SmoothingMode=SmoothingMode.AntiAlias;
 g.ScaleTransform(size/256f,size/256f);
 using GraphicsPath circle=new();
 circle.AddEllipse(7,7,242,242);
 using LinearGradientBrush metal=new(new Point(34,30),new Point(210,240),Color.White,Color.FromArgb(95,102,125));
 metal.InterpolationColors=new ColorBlend{Positions=new[]{0f,.19f,.44f,.67f,1f},Colors=new[]{Color.White,Color.FromArgb(209,221,255),Color.FromArgb(66,72,95),Color.FromArgb(123,135,166),Color.White}};
 g.FillPath(metal,circle);
 using GraphicsPath shadow=new();
 shadow.AddEllipse(12,12,232,232);
 using PathGradientBrush obsidian=new(shadow);
 obsidian.CenterPoint=new PointF(80,45);
 obsidian.CenterColor=Color.FromArgb(43,46,57);
 obsidian.SurroundColors=new[]{Color.FromArgb(3,3,7)};
 g.FillPath(obsidian,shadow);
 using GraphicsPath arc=new(FillMode.Alternate);
 arc.AddEllipse(38,38,180,180);
 using GraphicsPath cut=new();
 cut.AddEllipse(74,54,164,164);
 g.SetClip(cut,CombineMode.Exclude);
 g.FillPath(metal,arc);
 g.ResetClip();
 using GraphicsPath flare=new();
 flare.AddPolygon(new PointF[]{new(180,35),new(187,66),new(219,74),new(187,81),new(180,112),new(173,81),new(142,74),new(173,66)});
 g.FillPath(Brushes.White,flare);
 using MemoryStream data=new();
 bitmap.Save(data,ImageFormat.Png);
 images.Add(data.ToArray());
}
using BinaryWriter ico=new(File.Create(args[0]));
ico.Write((short)0);ico.Write((short)1);ico.Write((short)sizes.Length);
int off=6+sizes.Length*16;
for(int i=0;i<sizes.Length;i++){
 ico.Write((byte)sizes[i]);ico.Write((byte)sizes[i]);ico.Write((short)0);ico.Write((short)1);ico.Write((short)32);
 ico.Write(images[i].Length);ico.Write(off);off+=images[i].Length;
}
foreach(var data in images)ico.Write(data);
