#version 450

layout(location = 0) in vec2 clipPosition;
layout(location = 1) in vec3 vertexColor;
layout(location = 0) out vec3 fragmentColor;

layout(location = 2) in vec4 detail;
layout(location = 1) out vec4 info;

void main()
{
    gl_Position = vec4(clipPosition, 0.0, 1.0);
    info = detail;
    fragmentColor = vertexColor;
}
