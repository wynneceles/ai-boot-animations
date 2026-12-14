#include <metal_stdlib>
using namespace metal;

// Coordinates are in screen heights (+y down). All idle tracks repeat every eight seconds.
constant float PI = 3.14159265f, TAU = 6.28318531f;
constant float3 lilac = float3(.59,.44,1), ice = float3(.23,.64,1);
constant float3 pearl = float3(.88,.83,1), gold = float3(1,.61,.26);
constant float3 navy = float3(.025,.024,.097);
constexpr sampler plate(coord::normalized, address::clamp_to_edge, filter::linear, mip_filter::linear);
constexpr sampler ink(coord::normalized, address::clamp_to_zero, filter::linear, mip_filter::linear);

float sq(float x){return x*x;}
float bell(float t,float center,float w){return exp2(-sq((t-center)/w));}
float line(float v,float width) {return 1-smoothstep(width*.35,width*.65+.00075,abs(v));}
float2 polar(float a){return float2(cos(a),sin(a));}
float2 turn(float2 v,float a) {return v*cos(a)+float2(-v.y,v.x)*sin(a);}
float angle(float2 v){return atan2(v.y,v.x);}
float rand2(float2 v){
    float3 u = fract(v.xyx*float3(.123,.131,.137));
    u += dot(u,u.yzx+32.17);
    return fract((u.x+u.y)*u.z);
}
float shine(float2 p,float size){
    float r=length(p)/size;
    float2 v = abs(p)/size;
    return exp2(-r*r*130)*1.3 + .3*exp2(-r*7) +
        exp2(-65*min(v.x,v.y)-5*r)*1.9;
}
float3 spark(float2 p,float size,float3 tint) {
    float f = shine(p,size);
    return f*tint + f*f*.16;
}

// Three planes of suspended dust. Wrap in y, hide tile changes outside the frame.
float3 dust(float2 p,float phase,float scale,float id,float3 tint) {
    float2 uv = p*scale;
    uv.y += phase/TAU*scale*1.5;
    uv.x += .39*sin(phase+id+p.y*4.);
    float2 tile=floor(uv);
    tile.y -= floor(tile.y/(scale*1.5))*(scale*1.5);
    float a=rand2(tile+id), b=rand2(tile.yx-id*1.73);
    float2 offset=fract(uv)-.16-.68*float2(a,b);
    offset.x+=.08*sin(phase*2+TAU*b);
    float r=length(offset);
    float f=.5+.5*sin(phase*float(1+int(a*3))+b*TAU);
    float z=(.04+.83*f*f)*smoothstep(.21,.88,a);
    float glow=exp2(-r*r*380.)*.2+exp2(-r*r*3100.)*.94;
    if(a>.88) glow+=shine(offset,.19+f*.21);
    return z*glow*mix(tint,float3(1.),.36*b);
}
float3 stardust(float2 p,float ph,float3 tint) {
    return dust(p,ph,20,1.1,tint)*.62+dust(p,ph,10,3.7,tint)*.73;
}

// Concentric astronomical scales. Ticks and inlaid stones have separate angular velocities.
float3 dial(float2 p,float radius,float ph,float3 metal) {
    float a=angle(p),r=length(p),d=r-radius;
    float n=cos(a*12-ph*2);
    float outer=line(d,.00145)+.44*line(d-.008,.0009)+.35*line(d+.041,.00095);
    float marks=step(-.029,d)*step(d,-.012)*line(sin(90*a+ph*3)*radius/90,.0014);
    marks*=.26+.74*step(-.017-.010*step(.95,n),d);
    float edge=step(.39,n)*line(d+.036,.003)*.65;
    float2 k=float2((fract((a+ph*.125)/TAU*8+.5)-.5)*(TAU/8)*radius,d);
    float gem=abs(k.x)*1.55+abs(k.y);
    float g=line(gem-.014,.002)+.68*(1-smoothstep(.006,.008,gem));
    float c=.65+.35*cos(3*a+ph);
    return metal*((outer+marks+edge)*c+g+exp2(-200*abs(d))*.2)+spark(k,.075,metal)*pow(c,7.);
}
float3 belt(float2 p,float ph,float3 tint,float slope) {
    float path=p.y-slope*p.x-.052*sin(p.x*5.-ph)-.014*sin(p.x*9.+ph*2);
    float pulse=pow(.5+.5*cos(7*p.x-2*ph),5.);
    float strand=path-.015*sin(p.x*11.-ph*2);
    float f=(.5+1.5*pulse)*line(path,.0013)+.32*line(strand,.0009);
    f+= (.23+pulse*.4)*exp2(-abs(path)*85.);
    float2 knot=float2((fract(p.x*1.114-ph/PI+.5)-.5)/1.114,path);
    return f*tint+spark(knot,.086,tint);
}
float3 wave(float2 p,float t,float3 tint) {
    float radius=.05+1.3*max(0.,t)*(1.4-.45*saturate(t));
    float gap=length(p)-radius;
    return tint*(line(gap,.002)*.85+exp2(-abs(gap)*33)*.94+line(gap+.026,.001))*
        smoothstep(0.,.085,t)*(1-smoothstep(.07,.72,t));
}
float3 scatter(float2 p,float t,float3 tint){
    if(t<0 || t>1.65) return 0;
    float r=length(p);
    float a=angle(p)*48/TAU;
    float j=floor(a), seed=rand2(float2(j,32));
    float d=(fract(a)-.5)*r;
    float travel=(.27+1.31*seed)*(1-exp2(-3*t));
    float f=bell(r,travel,.002+.049*exp2(-6*t))*bell(d,0,.006+.004*seed);
    return tint*f*2.6*(1-smoothstep(.05,1.6,t))*(.22+seed)*smoothstep(0.,.13,r);
}


// Perspective ray/plane intersection. size = card height at the central depth.
// bevel and the reflected highlight are evaluated in the moving card's frame.
float3 tarot(float3 bg,float2 p,float size,float roll,float yaw,float pitch,int index,float live) {
    if(size<.002 || live<.001 || length(p)>size*1.25) return bg;
    float3 ray=float3(turn(p,-roll),1.65);
    float3 u=float3(cos(yaw),0,-sin(yaw));
    float3 v=float3(sin(yaw)*sin(pitch),cos(pitch),cos(yaw)*sin(pitch));
    float3 normal=cross(u,v);
    float den=dot(ray,normal);
    if(abs(den)<.00001) return bg;
    float k=1.65*normal.z/den;
    if(k<0) return bg;
    float3 local=k*ray-float3(0,0,1.65);
    float2 q=float2(dot(local,u),dot(local,v))/size;
    float2 h=abs(q)-float2(.269,.478);
    float d=length(max(h,0.))+min(max(h.x,h.y),0.)-.022;
    float aa=.00085/size;
    float rim=1-smoothstep(-aa,aa,d);
    if(d>.16) return bg;
    float glint=pow(max(0.,cos(2.8*(q.x+.47*q.y)+yaw*2.4+pitch)),8.);
    float3 foil=mix(float3(.62,.60,1),float3(1,.91,.73),.5+.5*sin(3*q.y+yaw*2))+glint*.65;
    float3 col=mix(float3(.024,.025,.12),float3(.18,.105,.48),.49+.38*sin(8*q.y-4*q.x+yaw));
    float r=length(q),a=angle(q);
    float trim=line(d+.014,.016+aa)+line(d+.037,.005+aa);
    trim+=line(r-.2,.005+aa)+.52*line(r-.213,.003+aa);
    trim+=line(r-.18,.019)*step(.82,cos(40*a));
    float2 corner=abs(q)-float2(.21,.417);
    trim+=line(abs(corner.x)+abs(corner.y)-.04,.009+aa);
    float2 ornament=abs(q)-float2(0,.337);
    trim+=line(abs(ornament.x)*1.8+abs(ornament.y)-.07,.005+aa);
    trim+=shine(ornament,.096)+.46*line(q.x,.004)*step(.21,r)*step(r,.46);
    float dist;
    if(index%3==0){
        dist=max(r-.116,.101-length(q-float2(.055,-.038)));
    }else if(index%3==1){
        dist=r-.088;
        trim+=line(r-.115,.033)*step(.72,cos(a*16));
    }else{
        float2 f=sqrt(abs(q));
        dist=(f.x+f.y-.388)*.43;
        trim+=line(r-.133,.004+aa);
    }
    float glyph=1-smoothstep(-aa,aa,dist);
    col=mix(col,foil,saturate(trim+glyph)) + (glint*.12+.17*exp2(-11.*abs(dist)))*pearl;
    bg+=lilac*exp2(-max(0.,d)*34)*.33*live;
    return mix(bg,col,rim*live);
}
float3 crescent(float2 p,float rad,float phase) {
    float r=length(p);
    float gap=max(r-rad,rad*.89-length(p-rad*float2(.35,-.22)));
    float3 c=mix(pearl,float3(1.,.84,.58),smoothstep(-rad,rad,p.y))*(1-smoothstep(0.,.001,gap));
    c+=lilac*(.35*exp2(-abs(gap)*32.)+.27*exp2(-abs(gap)*200.));
    return c+spark(p-rad*polar(phase),.082,pearl);
}
// A pair of revolving stars leaves diminishing curved traces over the horizon.
float3 twins(float2 p,float ph,float r,float3 tint) {
    p=turn(p,.29);
    p.y*=2.7;
    float a=angle(p),d=length(p)-r;
    float tail=fract((ph-a)/TAU);
    float f=pow(1-tail,4.)*smoothstep(0.,.018,tail);
    float3 c=tint*f*(1.65*line(d,.004)+.5*line(d-.011,.003)+.57*exp2(-59*abs(d)));
    float2 delta=p-r*polar(ph);
    delta.y/=2.7;
    return c+spark(turn(delta,-.29),.21,tint);
}


// Directional light sweeps past the inked contours before the color reveal.
float4 develop(texture2d<float> layer,float2 uv,float4 src,float2 p,float t,bool isMoon) {
    float3 tinta=isMoon ? float3(.74,.6,1.) : float3(.34,.74,1.);
    float2 offs=float2(.00068,.001);
    float4 a1=layer.sample(ink,uv+offs,level(0)),a2=layer.sample(ink,uv-offs,level(0));
    float4 a=a1*a1.a-a2*a2.a;
    offs.x=-offs.x;
    float4 b1=layer.sample(ink,uv+offs,level(0)),b2=layer.sample(ink,uv-offs,level(0));
    float4 b=b1*b1.a-b2*b2.a;
    float edge=saturate((length(a)+length(b))*.9);
    float reveal=.37*p.x+.7*p.y+.18*length(p);
    float trace=smoothstep(-.23,.07,t-.75-reveal*.74);
    float x=t-2.02+.61*p.y+(isMoon ? -.39 : .39)*p.x;
    float f=smoothstep(-.15,.12,x);
    float3 contour=edge*tinta*(1.15+.38*cos(p.x*8+t*4)) + .068*src.rgb;
    float3 rgb=mix(contour,src.rgb,f)+tinta*bell(x,0,.073)*(.27*src.a+.75*edge);
    return float4(rgb,saturate((.48+.52*f)*src.a+edge))*trace;
}

// Camera and actor registration are independent. Pan, roll and focus change with each cut.
struct Camera {float scale,roll;float2 anchor;};
Camera camera(int shot,bool moon,float t,float ph) {
    float breath=sin(2*ph);
    Camera c;
    if(shot==0) {
        float zoom=1.-smoothstep(.65,3.5,t);
        c.scale=1.233+.67*zoom+.07*sq(max(0.,t-3.35));
        c.roll=(moon?1:-1)*(.08*zoom-.029);
        c.anchor=float2((moon?1.:-1.)*(.008+.25*zoom),.135+.111*zoom+.009*breath);
    } else if(shot==1) {
        float pull=1-smoothstep(moon?4.4:4.9,moon?5.95:6.65,t);
        float push=smoothstep(moon?7.15:8.,moon?9.4:9.83,t);
        if(moon) {
            c.scale=1.239+.51*pull+.286*push;
            c.anchor=float2(.012+.155*pull+.125*push,.137+.03*push+.006*breath);
            c.roll=.048*pull-.012+.017*sin(ph);
        }else{
            c.scale=1.218+.55*pull+.94*push;
            c.anchor=float2(.001+.06*pull-.098*push,.1+.048*pull+.11*push+.007*breath);
            c.roll=-.13*pull+.09*push-.018;
        }
    } else {
        float entry=1.-smoothstep(moon?10.03:9.9,moon?11.44:11.2,t);
        float bump=moon ? bell(t,11.05,.11) : bell(t,10.02,.082);
        c.scale=(moon?1.241:1.217)+entry*(moon?.34:.113)+bump*.045+.008*sin(ph);
        c.anchor=float2((moon?.011:-.006)+.006*sin(ph)+entry*(moon?.035:-.041),
                        (moon?.139:.122)+entry*(moon?.046:-.107)+breath*.005);
        c.roll=(moon?-.051:.06)*entry+.006*cos(ph);
    }
    return c;
}
float2 stage(Camera c,float2 uv) {
    return turn((uv-.5)*float2(1.5,1.)*c.scale,c.roll)+c.anchor;
}
float2 localUV(Camera c,float2 point) {
    return turn(point-c.anchor,-c.roll)/c.scale/float2(1.5,1.)+.5;
}

// Orbital paths accelerate in depth. Every card has an independent angle, lag and reflection.
float3 deal(float3 col,float2 p,float2 slot,float t,float ph) {
    for(int i=0;i<7;i++){
        float j=float(i);
        float born=smoothstep(4.52+j*.15,5.04+j*.15,t);
        float exit=smoothstep(6.25+j*.135,7.62+j*.135,t);
        float a=PI*(.68+j*.247)+.24*sin(2*t+j*.12)+.63*(1-born)+1.24*exit;
        float2 orbit=float2(.72,.404)*polar(a);
        float depth=.9+.25*sin(a*2.+.7);
        float2 center=mix(slot,orbit,born*(1-exit));
        center.y-=.28*sin(exit*PI);
        float size=(.158+.032*sin(ph+j))*depth*born*(1-exit);
        float nearEye=length((center-float2(.02,-.04))*float2(1.,1.27));
        size*=smoothstep(.11,.26,nearEye);
        float yaw=(1-born)*PI*2+(exit*PI)+.62*sin(1.92*t+j);
        col=tarot(col,p-center,size,a+PI/2+.12*sin(j+t),yaw,.12*cos(j+2*t),i,1.-exit);
    }
    float f=smoothstep(6.99,7.92,t);
    float flip=smoothstep(7.25,8.42,t);
    float launch=smoothstep(9.38,10.22,t);
    float2 center=slot+float2(.021*cos(3*ph),.022*sin(5*ph)-.038*f);
    float3 tint=mix(lilac,gold,.55);
    float2 delta=p-center;
    col+=tint*(.55*exp2(-length(delta)*16.)+shine(delta,.138)*.74)*smoothstep(4.56,5.32,t)*(1.-f);
    col+=wave(delta,t-7.43,lilac)+scatter(delta,t-7.43,pearl);
    center=mix(center,float2(0),launch);
    float growth=1./max(.065,1.-launch*.97);
    return tarot(col,p-center,(.235+.012*sin(ph*3))*f*growth,-.21+.11*cos(ph)+launch*.52,
                 TAU*flip-.23*sin(ph)*(1-launch),.12*(1-launch),0,f*(1.-smoothstep(10.20,10.57,t)));
}
float3 arcLight(float2 p,float t,float skew,float3 tint){
    float d=p.y-skew*p.x;
    float ramp=smoothstep(-.08,.035,t)*(1.-smoothstep(.075,.57,t));
    float gap=d-.09*t;
    float3 c=tint*(.38*exp2(-27*abs(gap))+.94*line(gap,.006)+.67*line(gap-.012,.001))*ramp;
    return c+spark(float2(p.x-(t-.035)*7,gap),.57,tint)*ramp;
}
float3 cosmos(texture2d<float> sky,float2 p,float t,float ph,bool moon,int shot,Camera cam) {
    float start=smoothstep(.24,2.69,t);
    float2 q=turn(p-cam.anchor*.086,(moon ? -.012:.02)*sin(ph)-cam.roll*.32);
    float2 uv=.5+q/float2(1.77778,1.)/(1.095+(cam.scale-1.25)*.27);
    float3 c=sky.sample(plate,uv,level(0)).rgb;
    c=mix(navy*.39,c*(moon?.77:.85),start);
    float3 tint=moon?lilac:ice;
    float2 hub=p-cam.anchor*.5;
    float launch=1.-smoothstep(.23,1.14,t);
    float angle0=ph+launch*1.6;
    float radius=.41-.32*launch+.014*sin(ph);
    if(moon) {
        float2 center=hub+float2(.062,.057);
        c+=dial(center,radius+.05,angle0,mix(lilac,gold,.51))*.81;
        c+=dial(center,radius+.28,-angle0,lilac)*.45;
        c+=crescent(center,.37-.31*launch,ph)*(.29+.54*launch);
        float2 d=turn(center,-.32);
        d.y*=2.93;
        c+=.44*tint*line(length(d)-.808,.0028);
    } else {
        c+=dial(hub,radius+.139,angle0,ice)*.57;
        c+=twins(hub,angle0*2.,.74-.655*launch,ice);
        c+=twins(hub,angle0*2.+PI,.74-.655*launch,gold);
        float2 flare=abs(hub);
        float d=sqrt(flare.x)+sqrt(flare.y);
        c+=ice*(1.-smoothstep(.69,.79,d))*.88;
        c+=.19*ice*exp2(-15.*abs(d-.77));
    }
    c+=stardust(p+cam.anchor*.27,ph,pearl);
    c+=spark(hub,.16+bell(t,.39,.18)*.52,tint)*(1-smoothstep(.3,1.44,t));
    return c;
}


// ACTOR_SOURCE
// Animated key light, controlled by the two arcs crossing above the horizon.
float3 illuminate(float3 rgb,float2 uv,float ph,float t,bool moon){
    float sweep=cos(ph*2.-uv.x*4.-uv.y*1.4);
    float a=pow(.5+.5*sweep,9.);
    float cool=smoothstep(.41,.95,uv.x);
    return rgb*(.955+a*.04)+rgb*rgb*(moon?lilac:ice)*(.042+.12*a)*cool;
}
float4 character(texture2d<float> cel,float2 uv,float2 p,float ph,float t,int shot,bool moon) {
    float4 body=cel.sample(ink,uv,level(0));
    body.rgb*=body.a;
    body.rgb=illuminate(body.rgb,uv,ph,t,moon);
    if(t<2.94) body=develop(cel,uv,body,p,t,moon);
    return body;
}

float3 frame(float2 p, float t, bool moon, texture2d<float> sky,texture2d<float> first,
             texture2d<float> second,texture2d<float> last,texture2d<float> clean,texture2d<float> blink1,texture2d<float> blink2,texture2d<float> raised, InkLayers layers) {
    float ph=TAU*fract((t-14.)/8.);
    float change=moon?4.46:4.61, impact=moon?10.19:9.97;
    int shot=t<change ? 0 : ((moon ? t<impact : irisSpace(p,t).x>0.) ? 1:2);
    Camera cam=moon ? camera(shot,true,t,ph) : geminiCamera(t,ph,shot);
    float2 uv=localUV(cam,p);
    float3 col=cosmos(sky,p,t,ph,moon,shot,cam);
    float2 src=moon ? drawingPoint(uv,t,ph,shot,true) : geminiRig(uv*art,t,ph,shot);
    float4 actor;
    if(shot==0) actor=character(first,src/art,p,ph,t,shot,moon);
    else if(shot==1) actor=moon ? character(second,src/art,p,ph,t,shot,true) : character(layers.body,src/art,p,ph,t,shot,false);
    else {
        actor=character(clean,src/art,p,ph,t,shot,moon);
        if(moon) {
            // Match the line quality of the key drawing along the outer contour.
            float replace=smoothstep(368.,391.,src.y)*smoothstep(408.,479.,src.x)*(1.-smoothstep(1011.,1080.,src.x));
            float4 original=character(last,src/art,p,ph,t,shot,moon);
            actor=mix(original,actor,replace*smoothstep(.87,.98,original.a));
        }
    }
    if(shot==1) actor.rgb=eyes(actor.rgb,src,t,ph,moon,shot,blink1);
    if(shot==2) actor.rgb=eyes(actor.rgb,src,t,ph,moon,shot,blink2);
    actor.rgb+=jewelry(src,t,ph,shot,moon);
    if(!moon) {
        if(shot==0) {
            actor=wakeCel(actor,layers.waking,src,t);
            actor=voiceCel(actor,layers.waking,src,0,t);
        } else actor=voiceCel(actor,layers.talking,src,shot,t);
        if(shot==1) {
            actor=openLayer(actor,second,uv*art,src,t,ph,false);
            actor=openLayer(actor,second,uv*art,src,t,ph,true);
        }
        if(t>=4.395 && t<4.819) actor=turnCel(layers.angles,p,t);
    }
    if(shot==2) {
        if(moon) actor=fan(last,actor,uv*art,t,ph);
        else actor=crossArms(last,raised,actor,uv*art,t,ph);
    }
    col=col*(1.-actor.a)+actor.rgb;
    float3 theme=moon?lilac:ice;
    if(moon){
        if(shot==1) col=deal(col,p,stage(cam,float2(.144,.472)),t,ph);
        if(t>3.64 && t<5.13){
            float progress=smoothstep(3.64,5.13,t);
            float x=(t-change)*4.;
            float sz=.098+3.53*bell(t,change,.239);
            col=tarot(col,p-float2(x,.18*sin(2*PI*progress)),sz,-.3+.26*progress,
                      (progress-.54)*PI*1.2,.14-.22*progress,2,1);
        }
        col+=wave(p,t-impact,lilac)+scatter(p,t-impact,pearl);
        col+=pearl*(.94*bell(t,impact,.105)+.3*bell(t,11.07,.077));
    } else {
        float2 point=place(highArm(t,ph),float2(682,760));
        point.y=place(lowArm(t,ph),float2(682,760)).y;
        float2 contact=stage(cam,point/art);
        col+=.72*(arcLight(p-contact,t-impact,0.,ice)+arcLight(p.yx-contact.yx,t-impact,0.,gold));
        col+=.64*wave(p-contact,t-impact,ice)+scatter(p-contact,t-impact,gold);
        col+=pearl*bell(t,impact,.069)*.19;
    }
    float ribbons= .4*smoothstep(1.6,2.5,t)+bell(t,change-.36,.53)*.39+bell(t,impact,.43)*.47;
    col+=belt(p-float2(0,.284+.053*sin(2*ph)),ph*2,theme,moon?-.21:.24)*ribbons;
    col+=belt(p-float2(0,.414),-ph,gold,moon?.17:-.21)*ribbons*.68;
    col+=dust(p,ph,6,8.47,moon ? float3(1.,.73,.45) : pearl)*.8;
    if(!moon) col=irisWipe(col,p,t);
    col*=1.-.31*smoothstep(.49,1.14,length(p));
    col*=1.-.17*smoothstep(.18,.58,p.y);
    col*=mix(.64,1.,smoothstep(0.,.32,t));
    return col;
}
kernel void render(texture2d<float> sky [[texture(0)]],texture2d<float> first [[texture(1)]],
                   texture2d<float> second [[texture(2)]],texture2d<float> last [[texture(3)]],
                   texture2d<float> clean [[texture(4)]],
                   texture2d<float> blink1 [[texture(5)]],texture2d<float> blink2 [[texture(6)]],
                   texture2d<float> raised [[texture(7)]],texture2d<float,access::write> output [[texture(8)]],
                   texture2d<float> wake [[texture(9)]],texture2d<float> voice [[texture(10)]],
                   texture2d<float> unbound [[texture(11)]],texture2d<float> turns [[texture(12)]],
                   constant float4 &args [[buffer(0)]],uint2 pix [[thread_position_in_grid]]) {
    float2 p=(float2(pix)+.5-args.zw*.5)/args.w;
    float t=args.x;
    bool moon=args.y==0;
    InkLayers layers={wake,voice,unbound,turns};
    // 180 degree shutter around fast cuts, with no extrapolation from previous frames.
    bool fast=moon ? (abs(t-4.46)<.65 || abs(t-10.19)<.56) :
                     (abs(t-4.598)<.66 || abs(t-5.68)<.65 || abs(t-9.37)<1.06);
    int samples=fast ? 4:1;
    float3 c=0;
    for(int k=0;k<samples;k++){
        float time=t+((k+.5)/samples-.5)/120.;
        c+=frame(p,time,moon,sky,first,second,last,clean,blink1,blink2,raised,layers);
    }
    c/=samples;
    c+= (rand2(float2(pix))-.5)*.006;
    output.write(float4(saturate(c),1.),pix);
}
