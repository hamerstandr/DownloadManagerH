using H.Core;
foreach(var code in Enumerable.Range(0,256)){
 if(Bus.Valid(true,(byte)code)!=(code>=1 && code<=4)) throw new Exception("Music protocol");
 if(Bus.Valid(false,(byte)code)!=(code==5 || code==6)) throw new Exception("Queue protocol");
}
foreach(var dark in new[]{true,false})
 foreach(var violet in new[]{true,false})
  if(!H.UI.Glass.Surface(dark,violet).IsFrozen) throw new Exception("Brush not frozen");
Console.WriteLine("512 command checks and four theme checks passed");