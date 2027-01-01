using System;
using System.Threading;

namespace IL76Runtime
{
    /// <summary>
    /// Draws one display page away from the game's main thread. The owner hands over its own copy of the readings, starts the drawing and
    /// takes the finished picture in a later frame. Each display has its own worker, so they are drawn side by side.
    /// </summary>
    internal sealed class PageWorker
    {
        const int Idle=0,Busy=1,Done=2;
        static readonly WaitCallback Run=o=>((PageWorker)o).Work();
        readonly Action paint;
        Exception fault;
        int state;
        internal PageWorker(Action paint){this.paint=paint;}
        internal bool Ready=>Volatile.Read(ref state)==Idle;
        internal void Start()
        {
            Volatile.Write(ref state,Busy);
            ThreadPool.UnsafeQueueUserWorkItem(Run,this);
        }
        void Work()
        {
            try{paint();}catch(Exception e){fault=e;}
            Volatile.Write(ref state,Done);
        }
        /// <summary>True once for every finished page; a failed drawing is reported to the owner here.</summary>
        internal bool Finished()
        {
            if(Volatile.Read(ref state)!=Done)return false;
            var e=fault;fault=null;
            Volatile.Write(ref state,Idle);
            if(e!=null)throw new InvalidOperationException("page drawing failed",e);
            return true;
        }
    }
}
