#version 450
#extension GL_GOOGLE_include_directive : require

layout(location = 0) in vec3 fragmentColor;
layout(location = 1) in vec3 position;
layout(location = 2) in vec3 fromEye;
layout(location = 3) flat in vec4 focus;
layout(location = 0) out vec4 outputColor;

layout(location = 4) flat in float material;
#include "material.glsl"

void main()
{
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
    if (focus.w > .5 && all(equal(floor(inside), focus.xyz)))
    {
        vec3 edge = abs(position - focus.xyz - .5);
        float second = max(min(edge.x, edge.y), min(max(edge.x, edge.y), edge.z));
        color = mix(color, vec3(.98, .88, .54), .09 + .86 * smoothstep(.472, .486, second));
    }
    float haze = smoothstep(14., 43., length(fromEye.xz));
    outputColor = vec4(mix(color, vec3(.48, .70, .90), haze), 1.);
}
