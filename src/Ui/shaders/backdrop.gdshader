shader_type canvas_item;
// The home screen's background: three slow fields of the focused game's colors on a dark base.
// The colors arrive already smoothed, so a focus change glides from one mood to the next.

uniform vec3 c_deep = vec3(0.02, 0.03, 0.06);
uniform vec3 c_primary = vec3(0.10, 0.16, 0.32);
uniform vec3 c_secondary = vec3(0.20, 0.12, 0.34);
uniform vec3 c_accent = vec3(0.55, 0.75, 1.0);
uniform float t = 0.0;
uniform float aspect = 1.7778;
uniform float dim = 0.0;

void fragment() {
	vec2 p = vec2((UV.x - 0.5) * aspect, UV.y - 0.5);
	vec2 a = vec2(-0.48 + 0.10 * sin(t * 0.11), -0.26 + 0.07 * cos(t * 0.13));
	vec2 b = vec2(0.56 + 0.09 * cos(t * 0.09), -0.02 + 0.09 * sin(t * 0.07));
	vec2 c = vec2(0.04 + 0.22 * sin(t * 0.05), 0.62);
	float fa = exp(-dot(p - a, p - a) * 2.0);
	float fb = exp(-dot(p - b, p - b) * 2.6);
	float fc = exp(-dot(p - c, p - c) * 3.2);
	// The game's colors arrive at full strength. Behind a screen of covers and text they are a mood, not a surface.
	vec3 col = c_deep * 0.8;
	col = mix(col, c_primary * 0.42, fa * 0.85);
	col = mix(col, c_secondary * 0.34, fb * 0.60);
	col += c_accent * fc * 0.035;
	// Darker toward the edges and the bottom, where the text is.
	col *= mix(1.0, 0.42, smoothstep(0.10, 0.95, length(p * vec2(0.8, 1.15))));
	col *= 1.0 - dim * 0.65;
	// One step of noise hides the banding that wide dark gradients show on 8-bit screens.
	float n = fract(sin(dot(FRAGCOORD.xy, vec2(12.9898, 78.233))) * 43758.5453);
	col += (n - 0.5) / 255.0 * 1.6;
	COLOR = vec4(col, 1.0);
}
