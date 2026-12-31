shader_type canvas_item;
// The home screen's background: three slow fields of color on a dark base, and over them whatever the user chose
// to have moving there. The colors arrive already smoothed, so a focus change glides from one mood to the next.

uniform vec3 c_deep = vec3(0.02, 0.03, 0.06);
uniform vec3 c_primary = vec3(0.10, 0.16, 0.32);
uniform vec3 c_secondary = vec3(0.20, 0.12, 0.34);
uniform vec3 c_accent = vec3(0.55, 0.75, 1.0);
uniform float t = 0.0;
uniform float aspect = 1.7778;
uniform float dim = 0.0;
// 0 soft light, 1 aurora, 2 stars, 3 floating lights, 4 waves, 5 grid, 6 the user's pictures.
uniform int style = 0;
// How strong the whole background is: below 1 is calmer, above is more vivid.
uniform float level = 1.0;
// A short swell when the focus moves or a game starts. It falls back to 0 by itself.
uniform float pulse = 0.0;
uniform sampler2D pic_a : filter_linear, repeat_disable;
uniform sampler2D pic_b : filter_linear, repeat_disable;
// Width over height of each picture, and how far the second has faded in over the first.
uniform float pic_a_aspect = 1.7778;
uniform float pic_b_aspect = 1.7778;
uniform float pic_mix = 0.0;

float hash(vec2 v) {
	return fract(sin(dot(v, vec2(127.1, 311.7))) * 43758.5453);
}

vec3 aurora(vec2 p) {
	vec3 sum = vec3(0.0);
	for (int i = 0; i < 3; i++) {
		float f = float(i);
		// Each band is a line that sways, bright along it and fading upward like a curtain.
		float y = -0.16 + 0.15 * f + 0.10 * sin(p.x * (1.3 + 0.4 * f) + t * (0.10 + 0.03 * f) + f * 2.1)
			+ 0.05 * sin(p.x * (3.1 + f) - t * 0.07 + f);
		float d = p.y - y;
		float band = exp(-d * d * (d > 0.0 ? 120.0 : 9.0));
		float folds = 0.55 + 0.45 * sin(p.x * (5.0 + 2.0 * f) + t * 0.16 + f * 1.7);
		vec3 tone = i == 0 ? mix(c_primary, c_accent, 0.25) : (i == 1 ? c_secondary : c_accent * 0.7);
		sum += tone * band * folds * 0.62;
	}
	return sum;
}

vec3 stars(vec2 p) {
	vec3 sum = vec3(0.0);
	for (int i = 0; i < 3; i++) {
		float f = float(i);
		float cells = 9.0 + 8.0 * f;
		// Nearer layers have fewer, larger stars and drift faster.
		vec2 q = p * cells + vec2(t * (0.050 - 0.014 * f), t * 0.012) + f * 17.0;
		vec2 cell = floor(q);
		vec2 at = vec2(hash(cell), hash(cell + 7.3)) * 0.7 + 0.15;
		float d = length(fract(q) - at);
		float there = step(0.55, hash(cell + 3.1));
		float twinkle = 0.55 + 0.45 * sin(t * (0.5 + 1.4 * hash(cell + 1.7)) + 6.2832 * hash(cell + 5.9));
		float size = 0.040 + 0.040 * hash(cell + 9.4);
		float star = smoothstep(size, 0.0, d);
		sum += mix(vec3(1.0), c_accent, 0.55) * star * star * there * twinkle * (0.85 - 0.18 * f);
	}
	return sum;
}

vec3 lights(vec2 p) {
	vec3 sum = vec3(0.0);
	for (int i = 0; i < 14; i++) {
		float f = float(i);
		float a = hash(vec2(f, 1.0)), b = hash(vec2(f, 2.0)), c = hash(vec2(f, 3.0));
		// Each light rises slowly, sways, and starts again below the screen when it has left at the top.
		float rise = fract(b + t * (0.006 + 0.010 * c));
		vec2 at = vec2((a - 0.5) * aspect * 1.1 + 0.05 * sin(t * 0.13 + f * 2.4), 0.75 - rise * 1.5);
		float r = 0.035 + 0.085 * c;
		float d = length(p - at);
		float disc = smoothstep(r, r * 0.55, d);
		float fade = smoothstep(0.0, 0.15, rise) * smoothstep(1.0, 0.8, rise);
		vec3 tone = mix(c_secondary, c_accent, hash(vec2(f, 4.0)));
		sum += tone * disc * fade * (0.08 + 0.14 * (1.0 - c));
	}
	return sum;
}

vec3 waves(vec2 p) {
	vec3 col = vec3(0.0);
	for (int i = 0; i < 4; i++) {
		float f = float(i);
		// Four sheets of water, the nearest lowest and quickest. Each lights up along its crest.
		float y = 0.06 + 0.11 * f + 0.045 * sin(p.x * (1.6 + 0.5 * f) + t * (0.16 + 0.05 * f) + f * 1.9)
			+ 0.020 * sin(p.x * (4.2 + f) - t * 0.11 + f * 0.7);
		float below = smoothstep(-0.004, 0.004, p.y - y);
		float crest = exp(-max(p.y - y, 0.0) * 26.0) * below;
		vec3 tone = mix(c_primary, c_secondary, f / 3.0);
		col = mix(col, tone * 0.16, below * 0.55);
		col += mix(tone, c_accent, 0.5) * crest * 0.16;
	}
	return col;
}

vec3 grid(vec2 p) {
	float horizon = 0.02;
	// A band of light along the horizon, and above it a low sun of the second color.
	vec3 col = mix(c_secondary, c_accent, 0.4) * exp(-abs(p.y - horizon) * 22.0) * 0.30;
	col += c_secondary * exp(-dot(p - vec2(0.0, horizon - 0.10), p - vec2(0.0, horizon - 0.10)) * 9.0) * 0.30 * step(p.y, horizon);
	if (p.y > horizon) {
		// A floor of lines running to the horizon. Its lines come toward the viewer.
		float depth = 0.16 / (p.y - horizon + 0.012);
		vec2 g = vec2(p.x * depth * 1.6, depth + t * 0.22);
		vec2 w = fwidth(g) * 1.2;
		vec2 line = smoothstep(w + 0.035, w, abs(fract(g) - 0.5));
		float far = smoothstep(13.0, 1.5, depth);
		col += mix(c_primary, c_accent, 0.55) * max(line.x, line.y) * far * 0.34;
	}
	return col;
}

vec3 picture(sampler2D pic, float pic_aspect, vec2 uv, float turn) {
	// The picture fills the screen whatever its shape, and moves a little closer and away again, very slowly.
	vec2 q = uv - 0.5;
	float fit = aspect / pic_aspect;
	if (fit > 1.0) q.y /= fit; else q.x *= fit;
	q *= 0.94 - 0.03 * sin(t * 0.021 + turn);
	q += vec2(0.012 * sin(t * 0.017 + turn), 0.008 * cos(t * 0.013 + turn));
	return texture(pic, q + 0.5).rgb;
}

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
	col += c_accent * fc * (0.035 + 0.05 * pulse);
	col += c_primary * fa * 0.10 * pulse;
	if (style == 1) col += aurora(p);
	else if (style == 2) col += stars(p);
	else if (style == 3) col += lights(p);
	else if (style == 4) col += waves(p);
	else if (style == 5) col += grid(p);
	else if (style == 6) {
		vec3 shown = mix(picture(pic_a, pic_a_aspect, UV, 0.0), picture(pic_b, pic_b_aspect, UV, 2.0), pic_mix);
		// The picture is the surface now. The colors stay as a tint, so the focused game still changes the mood.
		col = shown * 0.50 + col * 0.45;
	}
	col *= level;
	// Darker toward the edges and the bottom, where the text is.
	col *= mix(1.0, 0.42, smoothstep(0.10, 0.95, length(p * vec2(0.8, 1.15))));
	// White text has to stay readable on whatever was chosen, so the brightest parts are held back.
	col /= 1.0 + max(max(max(col.r, col.g), col.b) - 0.22, 0.0) * 1.6;
	col *= 1.0 - dim * 0.65;
	// One step of noise hides the banding that wide dark gradients show on 8-bit screens.
	float n = fract(sin(dot(FRAGCOORD.xy, vec2(12.9898, 78.233))) * 43758.5453);
	col += (n - 0.5) / 255.0 * 1.6;
	COLOR = vec4(col, 1.0);
}
