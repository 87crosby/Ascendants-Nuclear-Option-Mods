using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace J35Runtime
{
    public sealed partial class J35Cockpit
    {
        // These pivots belong to the cockpit view. Never write back to the flight model.
        Transform stick, throttle, handle;
        float handleStart=-1f;
        Vector3 handleRest;
        bool nativePage;
        MeshFilter pedalFilter, keyFilter;
        Mesh pedalOriginal, pedalLive, keyOriginal, keyLive, deckMesh;
        MeshRenderer deck;
        Material ink, keyInk;
        Vector3[] pedalRest, pedalNormals, pedalV, pedalN, keyRest, keyV;
        int[] capIndex;
        static readonly Vector3 Origin = new Vector3(0,.8670384f,4.8434436f);
        static Vector3 PanelOut => Vector3.Cross(PanelUp, Vector3.right);
        static readonly Vector3 Toe = new Vector3(0,-.0835f,-.0705f);
        bool deckReady, selecting, keyboard, timer, imperial;
        float lastYaw = 99, lastBrake, releaseAt, emission, timerStart, accumulated, initializedAt;
        int page, pressed=-1, selected=-1, pressCount, reference=1000;
        Screen leftPage, rightPage;
        float Elapsed => accumulated+(timer ? Time.time-timerStart : 0f);
        float speedScale => imperial ? .539957f : 1;
        float altScale => imperial ? 3.28084f : 1;
        float vsScale => imperial ? 196.8504f : 1;
        static readonly string[] Hints = {
            "Flight instruments","Engines and fuel","Flight controls","Airframe status","Flight timer","Ground track",
            "Dim displays","Brighten displays","Navigation","Systems","Engine readout","Control inputs","Timer","Flight data",
            "Navigation","Systems","Engine readout","Control inputs","Timer","Flight data",
            "Start or pause timer","Reset timer","Reset peak G","Change flight units","Decrease altitude reference","Increase altitude reference"
        };

        void BindDeck()
        {
            foreach (var t in cockpitPart.GetComponentsInChildren<Transform>(true))
            {
                if (t.name=="J35_Stick_Pivot") stick=t;
                if (t.name=="J35_Throttle_Pivot") throttle=t;
                if (t.name=="EjectHandle_Cockpit") { handle=t; handleRest=t.localPosition; }
                if (t.name=="Pedals_Cockpit") pedalFilter=t.GetComponent<MeshFilter>();
                if (t.name=="ConsoleSwitches_Cockpit") keyFilter=t.GetComponent<MeshFilter>();
            }
            foreach (var s in screens) if (s.id=="UFD") leftPage=s; else if (s.id=="RWD") rightPage=s;
            if (!stick || !throttle || !pedalFilter || !keyFilter || leftPage==null || rightPage==null)
                throw new InvalidOperationException("Flight deck hierarchy incomplete");
            // Keep the initial copy immutable. Shared aircraft meshes are never deformed.
            pedalOriginal=pedalFilter.sharedMesh; keyOriginal=keyFilter.sharedMesh;
            pedalRest=pedalOriginal.vertices; pedalV=new Vector3[pedalRest.Length];
            pedalNormals=pedalOriginal.normals; pedalN=new Vector3[pedalRest.Length];
            pedalLive=Instantiate(pedalOriginal); pedalLive.MarkDynamic(); pedalFilter.sharedMesh=pedalLive;
            keyRest=keyOriginal.vertices; keyV=keyOriginal.vertices;
            capIndex=new int[keyV.Length];
            var counts=new int[KeyPoints.Length];
            for (int i=0;i<keyV.Length;i++)
            {
                capIndex[i]=-1;
                for(int k=0;k<KeyPoints.Length;k++)
                {
                    Vector3 p=keyRest[i]+Origin-KeyPoints[k];
                    Vector3 n=k<8 ? PanelOut : Vector3.up;
                    float height=Vector3.Dot(p,n);
                    if (height < -.0078f || height > .0001f || Mathf.Abs(p.x)>.0216f ||
                        Mathf.Abs(Vector3.Dot(p,k<8 ? PanelUp : Vector3.forward))>(k<8 ? .0076f : .0211f)) continue;
                    capIndex[i]=k; counts[k]++; break;
                }
            }
            for(int k=0;k<counts.Length;k++) if(counts[k]<16)
                throw new InvalidOperationException("Unregistered cap "+k+" / "+counts[k]);
            keyLive=Instantiate(keyOriginal); keyLive.MarkDynamic(); keyFilter.sharedMesh=keyLive;
            var node=new GameObject("J35_Deck");
            node.transform.SetParent(keyFilter.transform,false); node.layer=keyFilter.gameObject.layer;
            deckMesh=new Mesh { name="J35_Deck_Graphics" }; deckMesh.MarkDynamic();
            node.AddComponent<MeshFilter>().sharedMesh=deckMesh;
            deck=node.AddComponent<MeshRenderer>(); deck.enabled=false;
            deck.shadowCastingMode=ShadowCastingMode.Off; deck.receiveShadows=false;
            ink=new Material(PageMaterial(cockpitPart.transform)){ name="J35_Deck_Emission" };
            ink.shaderKeywords=leftPage.renderer.sharedMaterial.shaderKeywords;
            deck.sharedMaterial=leftPage.renderer.sharedMaterial=rightPage.renderer.sharedMaterial=ink;
            // The lettering is part of the key mesh. A private copy of the panel
            // material passes the display light through its emission map.
            var caps=keyFilter.GetComponent<MeshRenderer>();
            if(caps && caps.sharedMaterial && caps.sharedMaterial.HasProperty("_EmissionMap") && caps.sharedMaterial.GetTexture("_EmissionMap"))
            {
                keyInk=new Material(caps.sharedMaterial){ name="J35_Key_Lettering" };
                keyInk.shaderKeywords=J35CockpitLogic.NativeTacKeywords();
                if(keyInk.HasProperty("_Metallic")) keyInk.SetFloat("_Metallic",0);
                if(keyInk.HasProperty("_Smoothness")) keyInk.SetFloat("_Smoothness",.32f);
                caps.sharedMaterial=keyInk;
            }
            else J35Log.Warn("Key lettering has no emission map and stays unlit.");
            LightLevel(J35CockpitConfig.EmissionValue);
            initializedAt=Time.time;
            aircraft.onEject+=LiftHandle;
            deckReady=true;
            J35Log.Info("Flight deck ready, 26 key caps, dual pedals, linked power levers and stick.");
        }

        void LightLevel(float level)
        {
            emission=Mathf.Clamp(level,.12f,2f);
            var c=new Color(emission,emission,emission,1);
            if(ink.HasProperty("_EmissionColor")) ink.SetColor("_EmissionColor",c);
            else ink.color=c;
            if(keyInk) keyInk.SetColor("_EmissionColor",c);
            VideoLight();
        }

        void LiftHandle() { handleStart=Time.time; }

        void DriveDeck()
        {
            if(!deckReady || !deck || !aircraft) return;
            try
            {
                if(handle && handleStart>=0)
                {
                    float t=Mathf.SmoothStep(0,1,(Time.time-handleStart)/.12f);
                    handle.localPosition=handleRest+new Vector3(0,.049f,-.012f)*t;
                }
                bool visible=CockpitDrawn() && !Dead();
                deck.enabled=visible;
                RefreshVideo(visible);
                if(!visible) { selecting=false; return; }
                var i=aircraft.GetInputs();
                // The stock Cockpit driver may be disabled if the HUD attaches after the plane.
                // Use its exact angular convention and the same already-filtered input values.
                stick.localRotation=Quaternion.Euler(i.pitch*9,0,-i.roll*9);
                throttle.localRotation=Quaternion.Euler(17*i.throttle,0,0);
                float yaw=Mathf.Clamp(i.yaw,-1,1), brake=Mathf.Clamp01(i.brake);
                if (Mathf.Abs(yaw-lastYaw)>.0001f || Mathf.Abs(brake-lastBrake)>.0001f)
                {
                    var tilt=Quaternion.Euler(14*brake,0,0);
                    for(int j=0;j<pedalRest.Length;j++)
                    {
                        Vector3 r=pedalRest[j];
                        pedalV[j]=Toe+tilt*(r-Toe)+Vector3.forward*(Mathf.Sign(r.x)*.037f*yaw);
                        pedalN[j]=tilt*pedalNormals[j];
                    }
                    pedalLive.vertices=pedalV; pedalLive.normals=pedalN;
                    lastYaw=yaw; lastBrake=brake;
                }
                if(pressed>=0 && Time.time>=releaseAt) Cap(-1);
                if(GameManager.IsLocalAircraft(aircraft) && Time.timeScale>0) PickKey();
                else selecting=false;
            }
            catch(Exception e) { J35Log.Error("Flight deck suspended: "+e); ReleaseDeck(); }
        }

        void Cap(int k)
        {
            pressed=k;
            Vector3 displacement=(k<8 ? PanelOut : Vector3.up)*.002f;
            for(int i=0;i<keyV.Length;i++) keyV[i]=k>=0 && capIndex[i]==k ? keyRest[i]-displacement : keyRest[i];
            keyLive.vertices=keyV;
            nextTick=0;
        }

        void Press(int k)
        {
            if(!deckReady || k<0 || k>=KeyNames.Length || Dead()) return;
            Cap(k); pressCount++; releaseAt=Time.time+.18f;
            VideoSelection(k);
            // Press MAP again to expose the stock center display when the
            // game actually mounted its native UI. Never switch to an empty texture.
            if(k==5 && page==5 && !nativePage && !liveCamera)
            {
                var native=cockpitPart.GetComponentInChildren<TacScreen>();
                nativePage=native && native.isActiveAndEnabled;
            }
            else if(k<6 || k>=20) nativePage=false;
            if(k<6) page=k;
            else if(k<8) LightLevel(emission+(k==6 ? -.15f : .15f));
            else if(k<14) { leftPage.page=k-8; BuildScreen(leftPage); }
            else if(k<20) { rightPage.page=k-14; BuildScreen(rightPage); }
            else if(k==20) { accumulated=Elapsed; timerStart=Time.time; timer=!timer; page=4; }
            else if(k==21) { accumulated=0; timerStart=Time.time; page=4; }
            else if(k==22) { gMax=data.G; page=0; }
            else if(k==23) { imperial=!imperial; page=0; }
            else { reference=Mathf.Clamp(reference+(k==24 ? -100 : 100),0,30000); page=0; }
        }

        // Diagnostics expose display state only, never a path to change aircraft inputs.
        string DeckState() => FormattableString.Invariant($"{page},{leftPage.page},{rightPage.page},{emission:F2},{timer},{Elapsed:F2},{gMax:F2},{imperial},{reference},{pressed},{pressCount},{drawn}");

        void PickKey()
        {
            bool toggle=Input.GetKeyDown(KeyCode.F8);
            if (!selecting && !toggle) return;
            SelectPanelKey(toggle,Input.GetKeyDown(KeyCode.Escape),
                Input.GetKeyDown(KeyCode.LeftBracket) ? -1 : Input.GetKeyDown(KeyCode.RightBracket) ? 1 : 0,
                Input.GetKeyDown(KeyCode.BackQuote),
                Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetMouseButtonDown(2));
        }

        void SelectPanelKey(bool toggle, bool cancel, int step, bool aim, bool operate)
        {
            if(toggle) { selecting=!selecting; keyboard=false; selected=-1; }
            if(cancel) selecting=false;
            if(!selecting) return;
            if(step!=0)
            {
                if(!keyboard) selected=step>0 ? 0 : KeyPoints.Length-1;
                else selected=(selected+KeyPoints.Length+step)%KeyPoints.Length;
                keyboard=true;
            }
            if(aim) keyboard=false;
            if(!keyboard)
            {
                var cam=SceneSingleton<CameraStateManager>.i?.cockpitCamRender;
                if(!cam) return;
                Vector2 point=Cursor.lockState==CursorLockMode.Locked ? cam.pixelRect.center : (Vector2)Input.mousePosition;
                selected=KeyAt(cam,point);
            }
            if(selected>=0 && operate) Press(selected);
        }

        int KeyAt(Camera cam,Vector2 point)
        {
            int found=-1;
            float best=cam.pixelHeight*.037f;
            for(int k=0;k<KeyPoints.Length;k++)
            {
                var p=cam.WorldToScreenPoint(deck.transform.TransformPoint(KeyPoints[k]-Origin));
                float delta=Vector2.Distance(point,p);
                if(p.z<=0 || delta>best) continue;
                best=delta; found=k;
            }
            return found;
        }

        void OnGUI()
        {
            if(!selecting || !deck || !deck.enabled || Time.timeScale<=0) return;
            float w=UnityEngine.Screen.width, h=UnityEngine.Screen.height;
            if(!keyboard && Cursor.lockState==CursorLockMode.Locked)
                GUI.Label(new Rect(w*.5f-4,h*.5f-10,20,22),"+");
            var label=selected<0 ? "Aim at a key" :
                (selected<8 ? "Main   " : selected<14 ? "Left   " : selected<20 ? "Right   " : "Utility   ")+Hints[selected];
            GUI.Box(new Rect(w*.5f-238,h-68,476,54),label+"\n[  ]  cycle     Enter / middle click  press     \u0060  aim     F8  exit");
        }

        void ReleaseDeck()
        {
            deckReady=selecting=false;
            ReleaseVideo();
            if(aircraft) aircraft.onEject-=LiftHandle;
            if(handle) handle.localPosition=handleRest;
            if(ink && leftPage!=null && rightPage!=null && leftPage.renderer && rightPage.renderer)
                leftPage.renderer.sharedMaterial=rightPage.renderer.sharedMaterial=litMat ? litMat : unlitMat;
            if(pedalFilter && pedalFilter.sharedMesh==pedalLive) pedalFilter.sharedMesh=pedalOriginal;
            if(keyFilter && keyFilter.sharedMesh==keyLive) keyFilter.sharedMesh=keyOriginal;
            if(deck) Destroy(deck.gameObject);
            if(deckMesh) Destroy(deckMesh);
            if(pedalLive) Destroy(pedalLive);
            if(keyLive) Destroy(keyLive);
            if(ink) Destroy(ink);
            if(keyInk) Destroy(keyInk);
        }
    }
}
