// The modern look's smoke layer, composited (SmokeLayer.cs): every smoke puff is drawn into a layer of its own, at half size,
// its optical depth and its depth-weighted colour added (SmokeSum), and this full-screen pass lays the sum over the scene: the
// opacity 1 - exp(-depth), so overlapping puffs build toward opaque and a heavy column is all but black at its source, the colour
// the puffs' depth-weighted mix, darker where the smoke is thick; the smoke by the eye adds at most smoke_cap's near depth. The
// layer already holds the puffs' own depth test against the scene, so what a wall or a car hides stays hidden. Drawn first of the
// transparent things; the sprites that follow (flames, glares) go over it, and the glares dim themselves where smoke lies in front
// of them (headlight_glare.gdshader, from the same layer).
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
#include "res://Shaders/smoke_cap.gdshaderinc"

uniform sampler2D layer : filter_linear, repeat_disable;
// the layer's second target: the depth-weighted distance (r), the near depth (g), the depth (a)
uniform sampler2D layer_d : filter_linear, repeat_disable;
// a mirror's layer (SmokeLayer's mirror views): its picture's size; another camera that shows this quad (one of another size) draws nothing
uniform vec2 view_size = vec2(0.0);

void vertex() {
	POSITION = vec4(VERTEX.xy * 2.0, 0.5, 1.0);
	if (view_size.x > 0.0 && any(greaterThan(abs(VIEWPORT_SIZE - view_size), vec2(0.5)))) POSITION = vec4(2.0, 2.0, 2.0, 1.0);
}

void fragment() {
	vec4 s = texture(layer, SCREEN_UV);
	if (s.a < 0.002) discard;
	float t = i76_smoke_tau(s.a, texture(layer_d, SCREEN_UV).g);
	float a = 1.0 - exp(-t);
	ALBEDO = s.rgb / s.a * i76_smoke_shade(t) * a;
	ALPHA = a;
}
