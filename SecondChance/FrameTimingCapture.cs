using System;
namespace SecondChance
{
    // Allocated only by the explicit debug command; no background sampling.
    internal sealed class FrameTimingCapture
    {
        private readonly float[] samples;
        private int warmup,index;
        public bool Complete=>index==samples.Length;
        public bool Sampling=>warmup==0 && !Complete;
        public FrameTimingCapture(int count=1200,int warmupFrames=120)
        {
            if(count<1 || count>6000 || warmupFrames<0) throw new ArgumentOutOfRangeException();
            samples=new float[count];warmup=warmupFrames;
        }
        public void Add(float milliseconds)
        {
            if(Complete || float.IsNaN(milliseconds) || float.IsInfinity(milliseconds) || milliseconds<=0) return;
            if(warmup>0){warmup--;return;}
            samples[index++]=milliseconds;
        }
        [Serializable] internal sealed class Report
        {
            public string label="",version="",mode="";
            public int count,framesOver25ms,framesOver33ms,framesOver50ms;
            public float meanMs,medianMs,p95Ms,p99Ms,maxMs;
            public bool modeChanged=false;
            public float[] frameMilliseconds;
            public LoadInfo loadStart=null,loadEnd=null;
            public int minimumMonsters=0,maximumMonsters=0;
            public float averageMonsters=0;
            public int mapCpuSamples=0;
            public float meanMapCpuMs=0,maxMapCallbackCpuMs=0;
        }
        [Serializable] internal sealed class LoadInfo
        {
            public string version="",scene="",difficulty="",view="",utc="";
            public int stage=0,stageClearCount=0,inventoryItems=0,inventoryTypes=0,monsters=0,voidMonsters=0,lunarMonsters=0,interactables=0;
            public float runSeconds=0,difficultyCoefficient=0,ambientLevel=0,playerLevel=0,zoom=0,panelWidth=0;
            public int sourceFaces=0,displayFaces=0,renderPages=0,pendingPages=0,pendingCells=0;
        }
        public Report Finish()
        {
            if(!Complete) throw new InvalidOperationException("Capture still in progress");
            var sorted=(float[])samples.Clone();Array.Sort(sorted);
            var result=new Report{count=index,frameMilliseconds=(float[])samples.Clone()};
            double sum=0;
            foreach(float value in samples)
            {
                sum+=value;
                if(value>25)result.framesOver25ms++;
                if(value>33.34f)result.framesOver33ms++;
                if(value>50)result.framesOver50ms++;
            }
            result.meanMs=(float)(sum/index);result.medianMs=Percentile(sorted,0.5);
            result.p95Ms=Percentile(sorted,0.95);result.p99Ms=Percentile(sorted,0.99);result.maxMs=sorted[index-1];
            return result;
        }
        private static float Percentile(float[] sorted,double fraction)=>sorted[Math.Max(0,(int)Math.Ceiling(sorted.Length*fraction)-1)];
    }
}
