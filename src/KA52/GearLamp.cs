using UnityEngine;

namespace Ka52
{
    // Two small annunciator lenses share the last cell of the dial sheet.
    internal sealed partial class InstrumentPanel
    {
        internal const float LampX=6,LampWidth=180,LampHeight=74,LampTitle=10,LampState=106;
        void Lens(float x,float y,string text,Color32 glass,Color32 ink)
        {
            Box(x-2,y-2,LampWidth+4,LampHeight+4,glass);
            Cell(x+3,y+3,LampWidth-6,LampHeight-6,Mix(glass,ink,60),2f);
            Label(x+LampWidth*.5f,y+LampHeight*.5f-17.5f,text,4,ink);
        }
        internal void DialsAndGear(Dial[] dials,float[] values,int columns,int cell,string gear)
        {
            Dials(dials,values,columns);
            float x=cell%columns*DialSize+LampX,y=cell/columns*DialSize;
            Lens(x,y+LampTitle,"GEAR",Well,Engraved);
            bool down=gear=="DOWN",up=gear=="UP",moving=gear=="MOVE";
            Lens(x,y+LampState,down?"DOWN":up?"UP":moving?"MOVE":"---",
                down?Fill1:moving?AmberFill:Well,down?Green:moving?Amber:up?White:Faint);
        }
    }
}
