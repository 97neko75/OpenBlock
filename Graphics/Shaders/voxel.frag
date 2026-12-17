#version 450
#extension GL_GOOGLE_include_directive : require

layout(location = 0) in vec3 fragmentColor;
layout(location = 1) in vec3 position;
layout(location = 2) in vec3 fromEye;
layout(location = 3) flat in vec4 focus;
layout(location = 0) out vec4 outputColor;

layout(location = 4) flat in float material;
layout(location = 5) in vec3 lighting;
layout(location = 6) flat in vec4 sun;
#include "material.glsl"

vec3 horizon(float daylight, float dusk)
{
    return mix(mix(vec3(.095,.12,.23), vec3(.74,.87,.95), daylight),
               vec3(1.,.58,.36), .78*dusk);
}

float cloudNoise(vec2 p)
{
    vec2 a = floor(p);
    vec2 f = smoothstep(vec2(0.), vec2(1.), fract(p));
    return mix(mix(hash21(a),hash21(a+vec2(1,0)),f.x),
               mix(hash21(a+vec2(0,1)),hash21(a+vec2(1,1)),f.x),f.y);
}

vec3 sky(vec3 ray, float daylight, float dusk)
{
    float h = max(ray.y,0.);
    vec3 zenith = mix(vec3(.025,.036,.115),vec3(.21,.55,.86),daylight);
    vec3 result = mix(horizon(daylight,dusk),zenith,sqrt(h));
    if (h <= 0.) return result;
    float alignSun = dot(ray,sun.xyz);
    float glow = pow(max(alignSun,0.),24.);
    result += vec3(1.,.55,.23)*glow*(.21+.47*dusk);
    result = mix(result,vec3(1.,.97,.78),smoothstep(.9972,.9975,alignSun));
    float moon = smoothstep(.9980,.99828,-alignSun);
    result += vec3(.62,.84,1.)*moon;
    vec2 star = ray.xz / (1.+h) * 185.;
    float sparkle = hash21(floor(star));
    result += (1.-daylight)*step(.978,sparkle)*smoothstep(.02,.3,h)
              *(1.-smoothstep(.06,.23,length(fract(star)-.5)))*(.65+.25*sin(sun.w*2.+sparkle*900.));
    vec2 cloud = ray.xz / (h+.06) * vec2(2.,3.) + vec2(sun.w*.023,0.);
    float shape = cloudNoise(cloud) + .32*cloudNoise(cloud*3.);
    float clouds = smoothstep(.83,.91,shape)*smoothstep(.05,.36,h);
    vec3 vapor = mix(vec3(.14,.19,.32),vec3(.97,.99,1.),daylight);
    vapor += dusk*vec3(.42,.13,.05);
    return mix(result,vapor,clouds*.71);
}

void main()
{
    float daylight = smoothstep(-.18,.32,sun.y);
    float dusk = 1.-smoothstep(.01,.32,abs(sun.y));
    if (material < 0.) {
        outputColor = vec4(sky(normalize(fromEye),daylight,dusk),1.);
        return;
    }
    float dist = length(fromEye);
    vec3 normal = normalize(cross(dFdx(position), dFdy(position)));
    if (dot(normal, fromEye) > 0.) normal = -normal;
    vec3 inside = position - normal * .002;
    vec3 cell = floor(inside);
    vec3 local = clamp(position - cell, 0., 1.);
    vec2 uv = abs(normal.y) > .5 ? local.xz :
              (abs(normal.x) > .5 ? local.zy : local.xy);
    vec2 seed = mod(cell.xz + cell.y * vec2(17., 7.), 251.);
    vec3 color = paint(fragmentColor, material, uv, seed, 1.-smoothstep(6., 23., dist));
    int id = int(material) & 255;
    if (id==29 || id==26) color*=1.35;
    float incidence = max(0.,dot(normal,sun.xyz));
    vec3 outdoor = mix(vec3(.16,.23,.42),vec3(.72,.77,.81)+.29*incidence,daylight);
    outdoor += dusk*vec3(.36,.09,.01)*(.28+incidence);
    float hand = lighting.z*(1.-smoothstep(.4,6.,dist));
    float pool = max(hand,lighting.y);
    vec3 illumination = vec3(.115,.128,.16) + lighting.x*lighting.x*outdoor;
    illumination += vec3(1.22,.81,.40)*pool*(.36+.64*pool);
    if (id==29 || id==26) illumination=max(illumination,vec3(.95));
    if (id == 5) {
        float wave = sin(position.x*3.+sun.w*1.2)+cos(position.z*4.-sun.w*1.7);
        color += vec3(.12,.15,.15)*smoothstep(1.63,1.98,wave);
    }
    if (id == 14) {
        float crystal = smoothstep(.38,.65,color.g);
        illumination = max(illumination, vec3(.80,.97,.99)*crystal);
    }
    if (id == 15) illumination = vec3(1.,.98,.92);
    color *= min(illumination,vec3(1.32,1.23,1.15));
    if (focus.w > .5 && all(equal(floor(inside), focus.xyz)))
    {
        vec3 edge = abs(position - focus.xyz - .5);
        float second = max(min(edge.x, edge.y), min(max(edge.x, edge.y), edge.z));
        color = mix(color, vec3(.98, .88, .54), .09 + .86 * smoothstep(.472, .486, second));
    }
    float reach = max(32.,abs(focus.w));
    float haze = smoothstep(reach*.57,reach,length(fromEye.xz));
    vec3 fog = mix(vec3(.043,.06,.085),horizon(daylight,dusk),smoothstep(.0,.5,lighting.x));
    outputColor = vec4(mix(color,fog,haze),1.);
}
