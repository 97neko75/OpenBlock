#version 450
#extension GL_GOOGLE_include_directive : require
#include "material.glsl"

layout(location = 0) in vec3 fragmentColor;
layout(location = 1) in vec4 info;
layout(location = 0) out vec4 outputColor;

void main()
{
    vec3 c = fragmentColor;
    if (info.z > .5)
        c = paint(c, round(info.z), info.xy, vec2(3., 7.), 1.);
    outputColor = vec4(c, info.w);
}
