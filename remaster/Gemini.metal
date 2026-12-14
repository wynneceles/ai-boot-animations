// Additional Antigravity cels, blocking and foreground wipe. All action is keyed in
// seconds. The idle rig uses only integer harmonics of the eight-second clock.
struct InkLayers {
    texture2d<float> waking;
    texture2d<float> talking;
    texture2d<float> body;
    texture2d<float> angles;
};
float ramp(float t,float a,float b) { return smoothstep(a,b,t); }
float beat(float t,float a,float b,float c) { return ramp(t,a,b)*(1.-ramp(t,b,c)); }
float spring(float t,float at,float frequency,float damping) {
    float x=max(0.,t-at);
    if(x>3.95) return 0.;
    return sin(frequency*x)*exp(-x*damping);
}
float chase(float t,float ph) {
    return 7.*sin(ph)+4.*sin(2.*ph-.3)-24.*bell(t,9.76,.245)+14.*bell(t,10.08,.085);
}

// The pauses and stressed syllables are marked against the RMS peaks of the actual
// voice track. The drawings for the open and closed mouth meet at the upper lip.
float speech(float t){
    float env=0;
    if(t<4.6){
        env=.72*bell(t,2.996,.067)+.39*bell(t,3.19,.046)+bell(t,3.37,.084)
            +.81*bell(t,3.639,.086)+.48*bell(t,3.85,.06)+.72*bell(t,4.044,.122)
            +.35*bell(t,4.292,.079);
    } else if(t<7.6){
        env=.93*bell(t,4.932,.098)+.83*bell(t,5.218,.11)+.31*bell(t,5.38,.06)
            +.82*bell(t,5.641,.072)+.87*bell(t,5.85,.103)+.39*bell(t,5.98,.042)
            +.88*bell(t,6.166,.121)+.39*bell(t,6.48,.075)+.22*bell(t,6.609,.05);
    } else if(t<10.15){
        env=.98*bell(t,8.36,.072)+.66*bell(t,8.515,.083)+.64*bell(t,8.746,.062)
            +.86*bell(t,8.919,.088)+.96*bell(t,9.081,.074)+.55*bell(t,9.34,.078)
            +.52*bell(t,9.49,.052)+.97*bell(t,9.686,.093)+.31*bell(t,9.961,.042);
    }
    return saturate(env);
}

float4 voiceCel(float4 base,texture2d<float> talk,float2 pos,int shot,float t){
    float amount=speech(t);
    if(amount<.055) return base;
    float2 mouth=shot==0 ? float2(1179,388) : (shot==1 ? float2(883,487) : float2(922,509));
    float tilt=shot==0 ? .094 : (shot==1 ? .22 : .42);
    float2 d=turn(pos-mouth,tilt);
    if(abs(d.x)>51. || abs(d.y)>39.) return base;
    float coverage=1.-smoothstep(.49,1.,length(d/float2(49.,31.)));
    float2 lip=d;
    float stretch=.24+.76*amount;
    lip.y+=clamp(lip.y,-5.,15.*stretch)*(1./stretch-1.);
    if(shot==0) {
        lip=turn(lip,-tilt)+float2(1181,389);
    } else {
        if(shot==2) lip.x*=.965;
        lip=turn(lip,-.22)+float2(883,487);
    }
    float4 speaking=at(talk,lip);
    // Match the face light at the perimeter of the new dialogue drawing.
    if(shot==0) speaking.rgb+=float3(.001,.019,.062)*speaking.a;
    return mix(base,speaking,coverage*smoothstep(.055,.27,amount));
}
float4 wakeCel(float4 base,texture2d<float> wake,float2 pos,float t){
    float open=ramp(t,2.43,2.78)*(1.-.95*blink(t,3.762));
    float2 d=pos-float2(1066,309);
    if(abs(d.x)>83. || abs(d.y)>61.) return base;
    float weight=(1.-smoothstep(.76,1.,length(d/float2(81,59))));
    float2 tap=pos;
    float h=.28+.72*open;
    tap.y-=clamp(324.-pos.y,0.,39.*h)*(1./h-1.);
    float4 eye=at(wake,tap);
    float lid=smoothstep(-7.,6.,d.y+38.*h-13.);
    return mix(base,eye,weight*lid*smoothstep(.03,.31,open));
}

// Small aim changes precede head movement. Keep the glints and lashes aligned.
float2 geminiGaze(float2 pos,int shot,float t,float ph) {
    if(shot==0) return pos;
    float2 l=shot==1?float2(798,424):float2(822,446);
    float2 r=shot==1?float2(932,387):float2(964,400);
    float2 d=pos.x<(l.x+r.x)*.5 ? pos-l : pos-r;
    float follow=shot==1 ? 3.7*(1.-ramp(t,4.84,5.11)) : 0.;
    float2 v=float2(follow+3.6*beat(t,6.06,6.26,6.94)-3.9*beat(t,8.58,8.74,9.14),2.*bell(t,9.69,.18));
    if(t>=10.3) v+=ramp(t,10.3,10.84)*float2(2.9*bell(ph,2.31,.47)-2.7*bell(ph,4.68,.35),1.4*sin(ph));
    return pos+v*(1.-smoothstep(.53,1.06,length(d/float2(30.,17.))));
}

// Pose the upper body from the waist. A second pivot at the base of the neck
// separates the head lead from the shoulder response. Wind travels out from the roots.
float2 geminiRig(float2 xy,float t,float ph,int shot){
    float2 p=xy;
    float idle=ramp(t,10.49,12.5);
    float rise=sin(2.*ph-.54)+.27*sin(3.*ph+.7);
    float bend=0., nod=0., side=0.;
    float2 anchor=float2(888,571);
    if(shot==0) {
        anchor=float2(1042,543);
        float inhale=ramp(t,1.33,2.6);
        nod=.139*(1.-inhale)-.047*bell(t,2.78,.35)+.061*bell(t,3.385,.245)
            -.043*bell(t,3.805,.23)+.081*ramp(t,3.86,4.5);
        bend=.047*(1.-inhale)-.034*ramp(t,3.56,4.49);
        side=14.*bell(t,3.49,.43)-18.*ramp(t,3.96,4.46);
    }else if(shot==1){
        float exit=ramp(t,8.32,9.23);
        bend=.062*(1.-ramp(t,4.65,5.47))-.037*bell(t,5.84,.47)+.049*bell(t,6.96,.46)-.075*exit;
        nod=.118*(1.-ramp(t,4.68,5.42))-.044*bell(t,5.55,.36)+.11*bell(t,6.31,.43)
            -.064*bell(t,7.28,.34)+.082*bell(t,8.1,.37)-.104*exit;
        side=26.*bell(t,5.3,.4)-17.*bell(t,6.46,.63)+47.*exit;
    }else{
        float prep=1.-ramp(t,9.34,9.97);
        bend=-.116*prep+.061*bell(t,10.074,.14)-.024*bell(t,10.4,.235)
             +idle*(.012*sin(ph)+.009*sin(2.*ph-.6));
        nod=.18*prep-.094*bell(t,9.925,.138)+.077*bell(t,10.219,.24)
            -.06*bell(t,10.8,.435)+.056*bell(t,11.6,.46)
            +idle*(.035*sin(ph+.36)+.014*sin(2.*ph-.32));
        side=chase(t,ph)+37.*prep;
    }
    float bob=7.2*rise+13.*bell(t,7.32,.36)+19.*bell(t,9.76,.19)-10.*bell(t,10.28,.19);
    p-=float2(side,bob);
    float2 spine=float2(872,984);
    p=turn(p-spine,-bend)+spine;
    float head=1.-smoothstep(anchor.y-30.,anchor.y+103.,p.y);
    p=turn(p-anchor,-nod*head)+anchor;
    float2 earBase=shot==0 ? float2(824,210) : float2(667,247);
    float2 farBase=shot==0 ? float2(1050,165) : float2(981,160);
    float twitch=.15*spring(t,2.21,17.,4.7)+.124*spring(t,5.23,18.,4.8)
        +.174*spring(t,7.,21.,4.)+.188*spring(t,9.94,19.,4.9);
    twitch+=idle*(.088*bell(ph,2.55,.095)-.047*bell(ph,2.74,.14)+.021*sin(3.*ph));
    float e=(1.-smoothstep(earBase.y-128.,earBase.y+25.,p.y))*(1.-smoothstep(60.,174.,abs(p.x-earBase.x)));
    p=turn(p-earBase,e*twitch)+earBase;
    float f=(1.-smoothstep(farBase.y-124.,farBase.y+15.,p.y))*(1.-smoothstep(46.,115.,abs(p.x-farBase.x)));
    p=turn(p-farBase,-f*(.58*twitch+.054*sin(3.*ph+.45)))+farBase;
    // A wave in the outer locks arrives later than in the near locks.
    float dx=p.x-(shot==0?1002.:856.);
    float r=smoothstep(181.,767.,abs(dx));
    float lag=r*3.34;
    float w=2.*ph-lag+.0018*p.y;
    float edge=1.-smoothstep(524.,874.,p.y);
    float k=r*mix(edge,1.,shot==0?.93:.35);
    float gust=1.+.97*bell(t,4.67+.23*r,.68)+.6*bell(t,6.06+.18*r,.46)+1.23*bell(t,10.+.33*r,.5);
    p.y+=k*(23.*sin(w)+12.*cos(3.*ph+.009*p.y-5.*r)+6.*sin(5.*ph-3.*r))*gust;
    p.x+=k*(14.*cos(w)+6.*sin(3.*ph+.011*p.y))*gust;
    // Allow a moving outer lock to extend into the overscan, with a continuous
    // derivative at the start of the margin. This keeps the painted edge off camera.
    float2 margin=float2(132.,85.);
    float2 dist=max(float2(0.),abs(p-art*.5)-(art*.5-margin));
    if(p.y<art.y*.5) dist.y=0.;
    p-=sign(p-art*.5)*dist*dist/(margin+dist);
    return geminiGaze(p,shot,t,ph);
}


// Inbetweens keyed on the pauses in "align ... my". Register the six drawings
// at the eye line to keep perspective and screen direction from changing abruptly.
constant float2 eyeRegistration[]={
    {375,185},{865,194},{1372,209},{342,722},{807,744},{1296,753}
};
float4 turnCel(texture2d<float> sheet,float2 screen,float t){
    float progress=saturate((t-4.395)/.424);
    float ease=smoothstep(0.,1.,progress);
    int i=int(progress>.18)+int(progress>.32)+int(progress>.46)+int(progress>.60)+int(progress>.77);
    float2 swing=mix(float2(.203,-.156),float2(.188,-.046),ease);
    swing.x-=.048*sin(progress*PI);
    swing.y-=.006*sin(progress*PI);
    float zoom=.00456+.00025*sin(PI*progress)-.00029*ease;
    float2 q=turn(screen-swing,.055*sin(PI*progress)-.267*ramp(progress,.54,1.))/zoom+eyeRegistration[i];
    float2 frameOrigin=float2(13.+(i%3)*507.,(i>2?512.:0.));
    float2 local=q-frameOrigin;
    if(local.x<=0 || local.x>495 || local.y<0 || local.y>502) return 0.;
    float4 inked=at(sheet,q);
    // Recover fine outlines in the close-up while leaving the alpha edges alone.
    float4 avg=.25*(at(sheet,q-float2(1,0))+at(sheet,q+float2(1,0))+
                     at(sheet,q-float2(0,1))+at(sheet,q+float2(0,1)));
    inked.rgb=clamp(inked.rgb+.6*(inked.rgb-avg.rgb),float3(0.),float3(inked.a));
    // Match the same violet iris as in the opening profile under the travelling light.
    if(i<=1 && distance(q,eyeRegistration[i])<14. && inked.r>inked.b && inked.g<.85) {
        float sat=smoothstep(.14,.44,inked.r-inked.b);
        inked.rgb=mix(inked.rgb,float3(.87*inked.r,.48*inked.g,1.06*inked.r),sat);
    }
    inked*=smoothstep(0.,36.,min(local.x,495.-local.x));
    return inked;
}
Camera geminiCamera(float t,float ph,int shot){
    Camera c;
    if(shot==0) {
        float wide=1.-ramp(t,.65,3.1), punch=ramp(t,3.66,4.478);
        c.scale=1.222+.61*wide+1.75*punch;
        c.roll=-.074*wide+.017-.042*punch;
        c.anchor=float2(-.025-.24*wide-.61*punch,.108+.094*wide+.365*punch+.011*sin(2.*ph));
    }else if(shot==1){
        float pull=1.-ramp(t,4.729,5.595);
        float inhale=bell(t,7.2,.664);
        float swoop=ramp(t,8.28,9.28);
        c.scale=1.193+1.74*pull+.16*inhale+.26*swoop;
        c.anchor=float2(-.018-.24*pull-.079*inhale-.022*swoop,.061+.2*pull+.075*inhale+.01*sin(2.*ph));
        c.roll=.106*pull-.022-.044*inhale+.031*swoop;
    }else{
        float pull=1.-ramp(t,9.25,10.02), impact=bell(t,10.038,.11);
        float settle=1.-ramp(t,10.12,11.87);
        c.scale=1.219+.229*pull+.088*impact+.057*settle+.009*sin(ph);
        c.roll=.004*cos(ph)-.108*pull+.014*spring(t,9.975,29.,7.4);
        c.anchor=float2(-.016-.083*pull+.006*sin(ph),.104-.059*settle+.02*pull+.006*cos(2.*ph));
    }
    return c;
}

// The open pose comprises two complete articulated arms, over an independently
// painted torso. A shoulder arc carries the elbow. Each hand has its own pivot.
constant float2 leadingArm[]={
    {0,216},{35,260},{255,678},{294,685},{304,708},{351,716},{365,696},{396,706},
    {377,741},{343,748},{332,765},{344,790},{357,781},{371,785},{392,812},{414,788},
    {457,765},{502,758},{540,735},{537,687},{565,669},{592,663},{586,630},
    {642,615},{686,555},{717,534},{747,532},{789,550},{837,592},{829,626},
    {768,740},{749,757},{751,787},{773,832},{780,890},{739,953},{711,1115},
    {-99,1115},{0,923},{42,893},{104,878},{180,883},{247,838},{301,829},{314,810},
    {301,788},{274,781},{234,797},{204,794},{221,763},{241,759},{255,728},{237,706},{245,696},{9,279}
};
constant float2 trailingArm[]={
    {1536,224},{1526,285},{1300,711},{1309,731},{1291,750},{1345,782},{1342,808},
    {1296,789},{1260,816},{1248,845},{1315,844},{1408,815},{1465,820},{1540,890},
    {1600,1112},{1064,1100},{1052,980},{1095,834},{1089,703},{1042,665},
    {1030,638},{1073,633},{1107,655},{1126,742},{1166,752},{1165,719},{1211,730},
    {1246,716},{1252,700},{1283,680},{1284,682},{1501,276}
};
struct Reach {float2 shoulder,hand;float sweep,twist,extend;float2 shift;};
Reach openPose(float t,float ph,bool left) {
    float lag=left ? 0. : .235;
    float u=t-lag;
    float lift=ramp(u,4.83,5.78);
    float twirl=beat(u,5.21,5.985,6.91);
    float relax=beat(u,6.23,7.27,8.84);
    float recoil=spring(u,5.54,9.4,3.5);
    float coil=beat(t,8.18,8.64,9.15), pass=ramp(t,8.71,9.32);
    Reach r;
    r.shoulder=left?float2(811,612):float2(1096,701);
    r.hand=left?float2(355,854):float2(1200,872);
    float s=left ? 1.:-1.;
    r.sweep=s*(-.6*(1.-lift)+.153*twirl-.111*relax+.101*recoil+.053*sin(2.*ph-lag));
    r.twist=s*(.51*twirl+.055*cos(t*2.7)-.134*relax+.28*(1.-lift));
    r.extend=1.+.116*twirl-.059*relax;
    r.shift=float2((left?-1.:1.)*15.*twirl, 6.*sin(2.*ph)-28.*twirl+12.*relax);
    if(left){
        r.sweep-=.19*coil+.316*pass;
        r.twist+=.58*pass;
        r.shift+=float2(29.,48.)*pass;
    }else{
        r.sweep+=.166*coil-.49*pass;
        r.twist-=1.12*pass;
        r.shift+=float2(-107.,-87.)*pass;
        r.extend+=.25*pass;
    }
    return r;
}
float2 openPoint(float2 p,float2 body,Reach pose,bool left) {
    // Keep the fabric attached at the shoulder seam as the torso turns.
    float2 delta=body-pose.shoulder;
    float free=smoothstep(76.,290.,length(delta));
    float2 follow=mix(body,p,free);
    float2 forearm=turn(follow-pose.shoulder-free*pose.shift,-free*pose.sweep)
        /mix(1.,pose.extend,free)+pose.shoulder;
    // Evaluate the hand in its own rigid space, even when it passes the shoulder.
    float2 wrist=turn(p-pose.shoulder-pose.shift,-pose.sweep)/pose.extend+pose.shoulder;
    float2 prop=turn(wrist-pose.hand,-pose.twist);
    float weight=1.-smoothstep(53.,185.,(left?1.:-1.)*prop.x);
    return mix(forearm,prop+pose.hand,weight);
}
float4 openLayer(float4 base,texture2d<float> cel,float2 p,float2 body,float t,float ph,bool left) {
    Reach pose=openPose(t,ph,left);
    float2 q=openPoint(p,body,pose,left);
    if(q.y<208. || (left ? q.x>843. : q.x<1026.)) return base;
    float2 coords=clamp(q,float2(.8),art-.8);
    float4 piece=at(cel,coords);
    piece.rgb*=.965+.025*cos(2.*ph-.8);
    float coverArm=left?MASK(q,leadingArm):MASK(q,trailingArm);
    // Blend into the underlying key drawing along the neckline and cuffs.
    if(left) {
        float seam=823.-.53*clamp(q.y-623.,0.,132.);
        coverArm*=1.-smoothstep(seam-23.,seam+11.,q.x);
    } else {
        coverArm*=max(smoothstep(1122.,1165.,q.x),smoothstep(1055.,1102.,q.x)*smoothstep(690.,754.,q.y));
    }
    float2 root=left?float2(293,743):float2(1254,748);
    float2 tip=left?float2(0,219):float2(1536,229);
    float u=ramp(t,left?5.25:5.54,left?6.09:6.42);
    float intensity=bell(t,left?5.79:6.09,.37);
    float3 tint=left?ice:gold;
    float2 d=turn(q-root,-angle(tip-root));
    float beam=exp2(-abs(d.y)*.056)*smoothstep(12.,84.,d.x)*(1.-smoothstep(535.,616.,d.x));
    piece.rgb+=tint*beam*(.12+.49*intensity);
    if(!left && t>8.94) {
        // The free end of the silk leaves the frame first.
        coverArm*=1.-ramp(t,8.94,9.23)*smoothstep(1320.,1533.,q.x)*smoothstep(788.,861.,q.y);
    }
    base=over(piece*coverArm,base);
    base.rgb+=spark(q-mix(root,tip,u),207.,tint)*intensity;
    base.rgb+=spark(q-root,119.,tint)*(.17+.38*bell(t,left?7.82:8.42,.46));
    return base;
}


// A silver edge crosses the near plane. The sign of the same moving edge selects
// the scene on either side, so the change is fully covered even during shutter samples.
float2 irisSpace(float2 p,float t) {
    float s=clamp((t-9.147)*2.58,-1.,1.);
    float2 q=turn(p,.75-.29*s);
    q.x-=1.42*sin(1.31*s);
    q.y-=.044-.42*s+.072*sin(3.8*s);
    return q;
}
float3 irisWipe(float3 under,float2 p,float t) {
    if(t<=8.76 || t>=9.54) return under;
    float2 q=irisSpace(p,t);
    float zoom=bell(t,9.147,.183);
    float width=.035+.094*zoom;
    float x=q.x/width;
    float a=abs(x);
    float3 metal=mix(float3(.13,.18,.45),float3(.63,.91,1.),saturate(x*.46+.51));
    metal=mix(metal,float3(.8,.89,1.),step(.58,a)*.76);
    metal+=.45*pearl*bell(a,.975,.088)+.21*ice*line(x,.06);
    metal+=float3(.86,.72,.76)*bell(q.y+.093*x,3.6*(t-9.16),.14);
    metal*=.83+.15*sin(13.*q.y+t*27.);
    float3 c=mix(under,metal,1.-smoothstep(.97,1.02,a));
    c+=ice*exp2(-abs(a-1.)*1.21)*.54+pearl*line(a-1.,.047);
    c+=ice*(.17*line(x+1.35,.052)+.54*line(x+1.55,.026)+.56*bell(x,-1.8,.56));
    // The four facets are drawn in the moving guard's local space.
    float2 v=turn(q,.25+2.1*(t-9.147))/(.075+.416*zoom);
    float2 b=abs(v);
    float d=max(b.x,b.y)+min(b.x,b.y)*2.85;
    float u=saturate(min(b.x,b.y)/(max(b.x,b.y)+.0001));
    float3 gem=mix(float3(.28,.82,1.),float3(.29,.12,.81),saturate(.5+v.y*.93));
    if(v.x*v.y<0.) gem=gem.zyx;
    gem*=.56+.54*u;
    gem+=float3(.58,.55,.41)*step(b.y,b.x)*saturate(.84-v.x);
    gem+=.21*pearl*line(b.x-b.y,.007)+float3(.15,.46,.54)*bell(d,.74,.08);
    gem+=.84*pearl*exp2(-8.*length(v));
    float3 border=mix(float3(.135,.121,.347),pearl,.42+.39*sin(angle(v)*4.+t*15.));
    border+=line(d-.956,.023)*.65+line(d-.816,.025)*.62;
    c=mix(c,mix(gem,border,smoothstep(.78,.81,d)),1.-smoothstep(.99,1.01,d));
    c+=spark(q,.46,ice)*.53+pearl*bell(d,1.,.025)*.47;
    return c;
}
