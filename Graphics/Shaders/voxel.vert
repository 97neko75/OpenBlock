#version 450

layout(location = 0) in vec3 worldPosition;
layout(location = 1) in vec3 vertexColor;
layout(location = 2) in float surface;
layout(location = 4) flat out float material;
layout(location = 0) out vec3 fragmentColor;

layout(location = 1) out vec3 position;
layout(location = 2) out vec3 fromEye;
layout(location = 3) flat out vec4 focus;

layout(push_constant) uniform Camera
{
    mat4 viewProjection;
    vec4 eye;
    vec4 target;
} camera;

void main()
{
    gl_Position = camera.viewProjection * vec4(worldPosition, 1.0);
    material = surface;
    fragmentColor = vertexColor;
    position = worldPosition;
    fromEye = worldPosition - camera.eye.xyz;
    focus = camera.target;
}
