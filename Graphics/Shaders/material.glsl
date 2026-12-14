// OpenBlock surface library. Positive Y points up on vertical faces.
float hash21(vec2 p)
{
    vec3 a = fract(p.xyx * vec3(.11369,.1031,.0973));
    a += dot(a, a.yzx + 27.17);
    return fract((a.x+a.y)*a.z);
}

float dash(float phase, float width)
{
    return 1.0 - step(width, abs(fract(phase)-.5));
}

vec3 paint(vec3 base, float surface, vec2 uv, vec2 seed, float detail)
{
    int id = int(surface) & 255;
    bool cap = surface >= 256.;
    vec2 p = (floor(clamp(uv,0.,.99999)*32.)+.5)/32.;
    vec2 q = p + seed;
    float n = hash21(floor(q*32.));
    float patchTone = hash21(floor(q*8.));
    float t = hash21(seed);
    vec3 c = base * (id==5 ? 1. : .94 + .12*t);
    if (detail <= 0.) return c;
    vec3 tint = c;
    if (id == 1 && cap)
    {
        // Meadow tufts in wind-aligned pairs.
        vec2 g = vec2(q.x-q.y*.33,q.y)*6.;
        float h = hash21(floor(g));
        vec2 a = fract(g);
        float blade = step(.62,a.y)*step(a.x,.22) + step(.34,a.y)*step(.39,a.x)*step(a.x,.55);
        tint *= .86 + .19*h + .11*patchTone;
        if (blade > .5 && h > .35) tint += vec3(.145,.115,.018);
        if (n > .996) tint += vec3(.29,.21,.1);
    }
    else if (id == 1 || id == 2)
    {
        float seam = floor(7.*p.y + .5*sin(8.*p.x + t*6.));
        tint *= .83 + .23*hash21(vec2(seam,t)) + .1*patchTone;
        if (n > .935) tint += vec3(.105,.082,.046);
        if (id == 1 && p.y > .83 + patchTone*.09)
            tint = c * vec3(.79,1.62,1.12) * (.78 + p.y*.21);
    }
    else if (id == 3 || id == 4)
    {
        vec2 g = vec2(q.x*.76, q.y + p.x*.24 + .055*sin(p.x*7.+t))*5.;
        float band = hash21(vec2(floor(g.y),seed.x));
        g.x += band;
        tint *= .77 + .29*band + .17*hash21(floor(g));
        if (fract(g.y)<.11 && band>.42) tint *= 1.23;
        if (id==4) tint *= .66 + .55*patchTone;
    }
    else if (id == 5)
    {
        float ripple = q.y*5. + .19*sin(q.x*6.283) + .09*sin(q.x*12.566+q.y*6.283);
        tint *= .93 + .075*sin(ripple*6.283);
        tint += vec3(.30,.23,.16)*dash(ripple,.054)*step(.54,patchTone);
    }
    else if (id == 6 || id == 9)
    {
        float drift = q.y*3. + .26*sin(q.x*6.283);
        tint *= .99 + .05*sin(drift*6.283);
        if (id==6 && n>.91) tint *= 1.11;
        if (id==9) tint += vec3(-.075,-.032,0.)*step(.7,patchTone);
    }
    else if (id == 7)
    {
        vec2 ring = (p-.5)*vec2(1.,1.13);
        float r = length(ring)+.012*sin(p.y*15.+t);
        float grain = cap ? r*8. : p.x*9.+.14*sin(6.*p.y+t*6.)+.1*patchTone;
        tint *= .92 + .16*patchTone - .24*dash(grain,.12) + .11*dash(grain+.24,.09);
        if (cap && r>.435) tint *= .66;
    }
    else if (id == 8)
    {
        vec2 g = q*5.;
        g.x += floor(g.y)*.5;
        vec2 leaf = fract(g)-.5;
        float h = hash21(floor(g));
        float d = abs(leaf.x+.52*leaf.y)+.72*abs(leaf.y);
        tint *= .67 + .33*h + .32*step(d,.41);
        if (d<.41 && leaf.x>0.) tint += vec3(.085,.10,.005);
    }
    else if (id == 10)
    {
        float plank = floor(p.y*4.);
        float grain = p.y*13. + .19*sin(p.x*6.+plank) + t;
        tint *= .92 + .16*hash21(vec2(plank,t)) - .13*dash(grain,.1);
        if (fract(p.y*4.)<.1) tint *= .59;
        if (fract(p.y*4.)>.9) tint *= 1.1;
    }
    else if (id == 11 || id == 12)
    {
        vec2 tile = p * (id==11 ? vec2(1.,2.) : vec2(2.,4.));
        tile.x += .5*mod(floor(tile.y),2.);
        vec2 gap = fract(tile);
        tint *= .89+.18*hash21(floor(tile)+seed)+.07*patchTone;
        if (gap.x<.04 || gap.y<.08) tint *= id==11 ? .55 : .73;
        else if (gap.y>.935) tint *= 1.14;
    }
    else if (id == 13)
    {
        vec2 v = abs(p-.5);
        float d = v.x+v.y;
        tint *= .74 + .28*step(d,.5) + .12*step(v.x,v.y);
        if (abs(d-.47)<.024 || d<.13 || d>.86)
            tint = vec3(1.,.79,.39)*base.g*1.24;
        else if (abs(d-.28)<.024) tint = vec3(.79,1.,.95)*base.g;
    }
    else if (id == 14)
    {
        // Staggered needles of teal crystal embedded in violet shale.
        vec2 g = vec2(p.x - .32*p.y, p.y)*vec2(4., 2.);
        g.y += hash21(vec2(floor(g.x),t));
        vec2 v = fract(g)-.5;
        float d = abs(v.x)*1.4+abs(v.y);
        tint *= .78 + .42*patchTone;
        if (d < .36) tint = mix(vec3(.18,.71,.81),vec3(.71,1.,.86),step(0.,v.x));
    }
    else if (id == 15)
    {
        // A brass cage around a glowing lozenge.
        vec2 v = abs(p-.5);
        float d = v.x+v.y;
        tint = vec3(.19,.16,.21);
        if (max(v.x,v.y)<.45) tint = vec3(.78,.42,.15);
        if (max(v.x,v.y)<.39) tint = vec3(.26,.19,.22);
        if (d<.38 || min(v.x,v.y)<.045) tint = vec3(1.,.67,.23);
        if (d<.27) tint = vec3(1.,.96,.69);
        if (min(v.x,v.y)>.31 && max(v.x,v.y)<.37) tint = vec3(1.,.77,.29);
    }
    else if (id == 16) {
        vec2 v = abs(p-.5);
        tint *= .92 + .13*hash21(vec2(floor(p.x*5.),t));
        if (fract(p.x*5.)<.14) tint *= .58;
        if (abs(v.x-v.y)<.055) tint=vec3(.93,.66,.35);
        if (max(v.x,v.y)>.395) tint=vec3(.15,.27,.31);
        if (min(v.x,v.y)>.415) tint=vec3(.93,.76,.48);
        if (v.x+v.y<.24) tint=vec3(.08,.19,.23);
        if (v.x+v.y<.16) tint=vec3(.32,.89,.75);
        if (v.x+v.y<.08) tint=vec3(.05,.3,.29);
    }
    else if (id == 17) {
        vec2 a=abs(p-.5);
        tint=vec3(.24,.16,.12)+patchTone*.07;
        if (max(a.x,a.y)>.405) tint=vec3(.68,.39,.21);
        if (max(a.x,a.y)>.46) tint=vec3(.96,.73,.4);
        if (a.x<.035 && p.y<.52) tint=vec3(.58,.83,.22);
        if (a.x<.32 && abs(p.y-.5-a.x*.58)+a.x*.37<.15)
            tint=p.x<.5?vec3(.37,.86,.56):vec3(.77,.93,.28);
        if(a.x+abs(p.y-.78)<.094) tint=vec3(1.,.78,.29);
    }
    if (id!=5) tint *= .96+.08*n;
    return mix(c,tint,detail);
}
