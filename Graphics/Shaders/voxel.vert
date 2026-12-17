#version 450

layout(location = 0) in vec3 worldPosition;
layout(location = 1) in vec3 vertexColor;
layout(location = 2) in float surface;
layout(location = 3) in vec2 voxelLight;
layout(location = 5) out vec3 lighting;
layout(location = 6) flat out vec4 sun;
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
    vec4 sun;
    vec4 look;
} camera;

void main()
{
    gl_Position = camera.viewProjection * vec4(worldPosition-camera.eye.xyz, 1.0);
    material = surface;
    fragmentColor = vertexColor;
    position = worldPosition;
    fromEye = worldPosition - camera.eye.xyz;
    focus = camera.target;
    lighting = vec3(voxelLight, camera.eye.w);
    sun = camera.sun;
    if (surface < 0.) {
        gl_Position = vec4(worldPosition.xy, .99999, 1.);
        vec3 forward = camera.look.xyz;
        vec3 right = normalize(cross(forward,vec3(0,1,0)));
        vec3 up = cross(right,forward);
        fromEye = forward + (right*worldPosition.x*camera.look.w - up*worldPosition.y)*.57735027;
    }
}
