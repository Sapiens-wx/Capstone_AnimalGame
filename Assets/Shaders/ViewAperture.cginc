#ifndef ANIMAL_GAME_VIEW_APERTURE
#define ANIMAL_GAME_VIEW_APERTURE

// Measure the edge in screen pixels so rectangle and circle share the same
// edge softness without changing how a circle fades near its center.
float ViewApertureDistance(float2 delta, float radius, float2 halfExtents)
{
    if (halfExtents.x <= 0.0)
        return length(delta);
    float2 edge = abs(delta) - halfExtents;
    return radius + max(edge.x, edge.y);
}

#endif
