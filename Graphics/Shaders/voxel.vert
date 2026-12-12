#version 450

layout(location = 0) in vec3 worldPosition;
layout(location = 1) in vec3 vertexColor;
layout(location = 0) out vec3 fragmentColor;

layout(push_constant) uniform Camera
{
    mat4 viewProjection;
} camera;

void main()
{
    gl_Position = camera.viewProjection * vec4(worldPosition, 1.0);
    fragmentColor = vertexColor;
}
