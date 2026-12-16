#ifndef NAVAL_DECK_PLANKS_INCLUDED
#define NAVAL_DECK_PLANKS_INCLUDED

// ShipLayoutMesh.TopColor encodes wood in the vertex colour. Other warm
// colours (including buff paint and linoleum) must not pick up seams.
float3 NavalDeckPlanks(float3 paint, float normalY, float localX, float pixel)
{
    const float width = .27; // metres across the ship
    float footprint = fwidth(localX) / width;
    if (normalY <= .9 || any(abs(paint - float3(.52, .37, .20)) > .003))
        return paint;

    float board = localX / width;
    float seam = 1 - smoothstep(.025, .06 + min(.25, pixel), abs(frac(board) - .5));
    float visibility = 1 - smoothstep(.18, .56, footprint);
    return paint * (1 + visibility * (.025 * sin(floor(board + .5) * 13.4) - .12 * seam));
}

#endif
