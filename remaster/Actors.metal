// Moving cels. Control points in the 1536 x 1024 original drawing space.
constant float2 art = float2(1536,1024);
float4 over(float4 fg,float4 bg) {return fg+bg*(1-fg.a);}
float4 at(texture2d<float> tex,float2 pos){float4 c=tex.sample(ink,pos/art,level(0));return float4(c.rgb*c.a,c.a);}
float cover(float2 p,constant float2 *polygon,int count) {
    // Even-odd fill with one-pixel analytic coverage at the boundary.
    bool inside=false;
    float d=1.e9;
    float2 a=polygon[count-1];
    for(int j=0;j<count;j++){
        float2 b=polygon[j],v=b-a;
        if((a.y>p.y)!=(b.y>p.y) && p.x<a.x+(p.y-a.y)*v.x/v.y) inside=!inside;
        float2 q=p-a-v*saturate(dot(p-a,v)/dot(v,v));
        d=min(d,dot(q,q));
        a=b;
    }
    return smoothstep(-.93,.93,(inside?1.:-1.)*sqrt(d));
}
struct Pose { float2 pivot, displacement; float rotation; };
float2 place(Pose pose,float2 p) {return turn(p-pose.pivot,pose.rotation)+pose.pivot+pose.displacement;}
float2 unplace(Pose pose,float2 p) {return turn(p-pose.pivot-pose.displacement,-pose.rotation)+pose.pivot;}

// Four natural blink phases: fast closing, closed hold, slower opening and recovery.
float blink(float time,float center){
    return smoothstep(-.095,-.02,time-center)*(1.-smoothstep(.024,.156,time-center));
}
float3 eyes(float3 col,float2 pix,float t,float ph,bool moon,int shot,texture2d<float> shut) {
    if(shot==0) return col;
    float amount=shot==1 ? blink(t,moon?7.48:7.33) : max(blink(ph,1.32),blink(ph,4.69));
    float2 left,right;
    if(moon) {
        left=shot==1 ? float2(705,402):float2(709,357);
        right=shot==1 ? float2(851,362):float2(846,338);
    } else {
        left=shot==1 ? float2(784,424):float2(808,448);
        right=shot==1 ? float2(937,385):float2(964,398);
    }
    if(amount>0.) {
        float2 mid=(left+right)*.5;
        float2 eye=turn(pix-mid,-angle(right-left));
        float2 halfBox=abs(eye)/float2(158.,49.);
        float coverage=1.-smoothstep(.69,1.,max(halfBox.x,halfBox.y));
        // Move the drawn lash with the upper lid. The eye highlights stay on the iris.
        float2 delta=float2(0.,(moon?16.:24.)*(1.-amount));
        float3 cel=at(shut,pix+delta).rgb;
        float h=smoothstep(-7.,6.,(amount-.52)*62.-eye.y);
        col=mix(col,cel,coverage*mix(h,amount,.37)*smoothstep(0.,.38,amount));
        if(amount>.75) col=mix(col,cel,coverage*smoothstep(.75,.99,amount));
    }
    float glint=(1.-amount)*pow(max(0.,cos(3.*ph+.2)),8.)*.66;
    return col+glint*(spark(pix-left-float2(9,-4),19.,pearl)+spark(pix-right-float2(-5,-6),17.,pearl));
}


// Rotoscope the hand and three cards separately so they open around the fingers.
constant float2 hand[]={
    {482,1100},{548,964},{596,893},{583,883},{651,785},{659,782},{690,705},{699,662},
    {703,650},{738,615},{760,588},{832,547},{832,557},{824,569},{782,601},{743,645},
    {794,623},{879,612},{876,624},{865,631},{805,650},{764,667},{804,661},{873,693},
    {868,699},{849,698},{808,686},{826,694},{846,723},{838,726},{829,723},{811,710},
    {776,712},{765,725},{740,774},{708,804},{705,816},{713,823},{668,913},{655,922},{615,1100}
};
constant float2 mainCard[]={{712,400},{853,397},{861,403},{865,621},{718,629}};
constant float2 leftCard[]={{572,473},{577,466},{695,415},{704,418},{716,448},{723,627},{669,675},{661,669}};
constant float2 rightCard[]={{876,414},{882,414},{1001,465},{1006,471},{917,675},{910,676},{851,654},{852,463}};
#define MASK(P,A) cover(P,A,sizeof(A)/sizeof(float2))
float4 fan(texture2d<float> sheet,float4 under,float2 p,float t,float ph) {
    // Damped wrist rotation, then the side cards separate one after another.
    float rise=1.-smoothstep(10.32,11.13,t), settle=bell(t,11.104,.14);
    Pose arm={{563,1046},{-65*rise+4*sin(2*ph),264*rise-14*settle+9*cos(2*ph)},
              -.22*rise+.02*settle+.014*sin(ph)};
    float2 q=unplace(arm,p);
    if(q.x<425 || q.x>1050 || q.y<340) return under;
    float2 pin=float2(782,642);
    float opening=.414*(1.-smoothstep(10.74,11.12,t))-.034*settle+.012*sin(3*ph);
    float2 l=turn(q-pin,-opening)+pin;
    float2 r=turn(q-pin,opening)+pin;
    float4 stack=at(sheet,l)*MASK(l,leftCard);
    stack=over(at(sheet,r)*MASK(r,rightCard),stack);
    stack=over(at(sheet,q)*MASK(q,mainCard),stack);
    float sweep=smoothstep(10.78,11.49,t);
    float light=bell(q.x+.45*q.y,692.+730.*sweep,51.)*bell(t,11.1,.265);
    stack.rgb+=stack.a*(light*pearl*.76);
    float t1=pow(.5+.5*cos(2*ph),7.);
    float t2=pow(.5+.5*cos(2*ph-PI),7.);
    stack.rgb+=stack.a*(spark(l-float2(679,542),104.,gold)*t1*.34+
                        spark(r-float2(893,542),114.,lilac)*t2*.62+
                        lilac*bell(length(q-float2(786,501)),0.,57.)*(.28+.14*sin(3*ph)));
    if(q.x<891 && q.y>542) stack=over(at(sheet,q)*MASK(q,hand),stack);
    return over(stack,under);
}

// Two separately pivoted arm cels. Keeping each complete prop rigid preserves straight edges.
constant float2 upperSleeve[]={
    {-150,566},{0,582},{55,612},{124,661},{183,690},{219,690},{263,670},{301,631},{333,615},{355,589},{393,565},{436,528},
    {474,505},{505,472},{520,474},{539,457},{551,457},{569,442},{613,371},{635,343},{654,337},{655,317},{643,310},
    {646,302},{662,300},{653,283},{635,271},{663,255},{680,227},{697,255},{724,271},
    {700,282},{695,299},{711,302},{709,316},{706,332},{735,367},{726,372},{740,405},
    {731,415},{715,454},{704,465},{721,496},{765,505},{799,496},{822,521},{797,548},{788,535},{752,531},{730,538},{717,546},{710,567},{710,1200},
    {655,1200},{655,607},{650,559},{635,543},{640,621},{635,662},{622,694},{589,740},
    {561,796},{530,832},{471,860},{451,906},{431,933},{414,982},{321,1015},{134,1050},{-150,1100}
};
constant float2 lowerSleeve[]={
    {0,761},{73,740},{866,740},{933,720},{965,673},{981,716},{1011,740},{1026,739},
    {1035,713},{1062,701},{1088,709},{1122,714},{1169,692},{1212,667},{1250,650},{1284,640},{1321,642},{1368,664},{1403,691},{1438,733},{1475,744},{1616,772},{1640,1130},{1132,1110},{1140,975},{1173,887},{1169,850},
    {1153,805},{1122,809},{1107,801},{1093,805},{1074,803},{1060,828},{1018,816},
    {1009,806},{1011,786},{993,788},{961,844},{934,794},{877,782},{74,781}
};
float recoil(float t,float start,float freq) {
    float u=max(t-start,0.);
    return u>2.8 ? 0. : sin(u*freq)*exp(-u*5.5);
}
Pose highArm(float t,float ph) {
    float ready=1.-smoothstep(9.07,9.91,t), kick=recoil(t,9.949,23.);
    Pose a={{662,722},{-183*ready+32*kick+9*cos(ph*2)+5*sin(ph),-107*ready+23*kick+13*sin(ph*2)},
            .32*ready-.059*kick+.023*sin(2*ph)+.011*cos(ph)};
    return a;
}
Pose lowArm(float t,float ph){
    float ready=1.-smoothstep(9.46,9.984,t), kick=recoil(t,9.983,19.);
    Pose b={{1337,795},{196*ready-31*kick+12*sin(ph*2)+23*bell(t,9.42,.16),101*ready-17*kick+9*cos(2*ph)},
            -.087*ready+.033*kick+.018*cos(ph*2)+.007*sin(ph)};
    return b;
}
float4 crossArms(texture2d<float> sheet,texture2d<float> raised,float4 under,float2 p,float t,float ph){
    float2 a=unplace(highArm(t,ph),p),b=unplace(lowArm(t,ph),p);
    float strike=bell(t,10.045,.157);
    if(a.x<826 && a.y>219) {
        float4 upper=at(raised,float2(a.x,min(a.y,1023.)))*MASK(a,upperSleeve);
        float wipe=bell(a.y,767+202*sin(ph*2),63.)*bell(a.x,684,23.);
        upper.rgb+=ice*wipe*.29*upper.a;
        under=over(upper,under);
    }
    if(b.y>630 && b.x>=0) {
        float4 lower=at(sheet,b)*MASK(b,lowerSleeve);
        float wipe=bell(b.x,456.+469.*sin(ph*2),63.)*bell(b.y,759.,21.);
        lower.rgb+=pearl*wipe*.45*lower.a;
        under=over(lower,under);
    }
    float2 contact=place(highArm(t,ph),float2(682,760));
    contact.y=place(lowArm(t,ph),float2(682,760)).y;
    float3 glint=spark(p-contact,144+275*strike,ice)*(.24+strike+.14*cos(3*ph))*smoothstep(9.81,9.96,t);
    glint+=spark(a-float2(682,522),96.,ice)*pow(.5+.5*cos(3*ph),8.);
    glint+=spark(b-float2(963,760),96.,pearl)*pow(.5-.5*cos(3*ph),8.);
    under.rgb+=glint;
    return under;
}


// Hinged wings and hair: the root follows the torso; the ends trail by up to half a beat.
// Use a pinhole projection with different depth for each wing. Keep the central face rigid.
float2 drawingPoint(float2 uv,float t,float ph,int shot,bool moon) {
    float2 p=uv*art;
    float x=p.x;
    float side=x<768 ? -1.:1.;
    float u=smoothstep(206.,760.,abs(x-768.));
    float body=smoothstep(370.,784.,p.y);
    float breath=sin(2*ph-.32);
    float head=1.-smoothstep(430.,660.,p.y);
    float2 pivot=moon?float2(783,535):float2(910,558);
    if(shot==0) {
        float lift=smoothstep(1.7,3.06,t);
        float tilt=(moon ? -1.:1.)*(1.-lift)*.12;
        p=turn(p-pivot,head*tilt)+pivot;
    }
    if(shot==2) p=turn(p-pivot,head*(.013*sin(ph)+.007*sin(ph*2)) )+pivot;
    p.y-=body*breath*3.3;
    if(moon) {
        float spreading=shot==0 ? (1.-smoothstep(1.87,3.26,t)) : 0.;
        float flap=.029*sin(2*ph-.38)+.013*cos(ph)+.225*spreading;
        float wing=u*(1.-smoothstep(346.,705.,p.y));
        float2 hinge=float2(768.+side*127.,546.);
        float arc=wing*flap;
        float2 local=turn(p-hinge,-side*arc);
        float z=1.+local.x*side/1780.*arc;
        p=hinge+float2(local.x/max(.8,cos(arc)),local.y)/z;
    }
    // Wind is strongest at the tips. Keep the hand and blades outside the wind rig.
    float hair=moon ? u*smoothstep(270.,496.,p.y) : u*(1.-smoothstep(498.,744.,p.y));
    if(shot==0 && !moon) hair=1.-smoothstep(140.,860.,x);
    if(shot==1){
        if(moon && x<768.) hair=0.;
        if(!moon) hair*=smoothstep(62.,137.,abs(p.y-(x<768.?1.77*x+213.:1.84*(1536.-x)+226.)));
    }
    float wind=2*ph-4.*u+side*.7;
    float strength=1.+.7*bell(t,2.5,.64)+.5*bell(t,10.,.67);
    p.y+=strength*hair*(16.*sin(wind)+8.*sin(3*ph+.009*p.y-u*6.));
    p.x+=strength*hair*(8.*cos(wind)+5.*sin(3*ph-.014*p.y));
    return p;
}
float3 jewelry(float2 p,float t,float ph,int shot,bool moon) {
    float2 gem;
    if(moon) gem=shot==0 ? float2(827,228) : (shot==1 ? float2(941,253):float2(937,251));
    else gem=shot==0 ? float2(900,254) : (shot==1 ? float2(1033,227):float2(1044,230));
    float glint=pow(.5+.5*cos(ph*3+1.),7.)*.52+bell(t,2.43,.19)+bell(t,5.58,.26);
    float3 color=spark(turn(p-gem,.22),115.,pearl)*glint;
    return color*smoothstep(1.64,2.32,t);
}
