#version 450

layout(location = 0) in vec2 clipPosition;
layout(location = 1) in vec3 vertexColor;
layout(location = 0) out vec3 fragmentColor;

void main()
{
    gl_Position = vec4(clipPosition, 0.0, 1.0);
    fragmentColor = vertexColor;
}
