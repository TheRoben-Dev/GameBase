shader_type canvas_item;
// One game card: rounded artwork with a soft shadow, and a glow and ring while it has focus.
// The quad is larger than the card by `margin` on every side, which is where shadow and glow live.
// The same card grows into the fullscreen splash: `radius` goes to zero and the hero image fades in.

uniform vec2 quad_size = vec2(352.0, 468.0);
uniform float margin = 60.0;
uniform float radius = 14.0;
uniform sampler2D art : filter_linear_mipmap, repeat_disable;
uniform float art_aspect = 0.6667;
uniform float loaded = 0.0;
uniform sampler2D hero : filter_linear, repeat_disable;
uniform float hero_aspect = 1.7778;
uniform float hero_mix = 0.0;
uniform vec3 c_deep = vec3(0.02, 0.03, 0.06);
uniform vec3 c_primary = vec3(0.10, 0.16, 0.32);
uniform vec3 c_secondary = vec3(0.20, 0.12, 0.34);
uniform vec3 c_accent = vec3(0.55, 0.75, 1.0);
uniform float focus = 0.0;
uniform float shade = 0.0;
uniform float shadow = 1.0;
uniform float opacity = 1.0;
// The focused card breathes: -1 to 1, and 0 for every other card.
uniform float breath = 0.0;
// A light passes over a card once when it takes the focus: 0 to 1 across the card, below 0 when it is not there.
uniform float sheen = -1.0;

float sd_round_box(vec2 p, vec2 b, float r) {
	vec2 q = abs(p) - b + r;
	return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

// Maps the box onto the middle of the texture so that the texture fills it, cropping what does not fit.
vec2 fill_uv(vec2 uv, float box_aspect, float tex_aspect) {
	vec2 s = vec2(1.0);
	if (box_aspect > tex_aspect) { s.y = tex_aspect / box_aspect; } else { s.x = box_aspect / tex_aspect; }
	return (uv - 0.5) * s + 0.5;
}

void fragment() {
	vec2 p = (UV - 0.5) * quad_size;
	vec2 half = quad_size * 0.5 - margin;
	float r = min(radius, min(half.x, half.y));
	float d = sd_round_box(p, half, r);
	float aa = max(fwidth(d), 0.0001);
	float inside = 1.0 - smoothstep(-aa * 0.5, aa * 0.5, d);

	vec2 uv = p / (2.0 * half) + 0.5;
	float box_aspect = half.x / half.y;
	// Before its artwork is ready, a card already shows the game's colors. Nothing ever pops in from grey.
	vec3 card = mix(c_primary, c_deep, smoothstep(0.0, 1.0, uv.y * 0.9));
	card = mix(card, c_secondary, 0.35 * smoothstep(0.9, 0.1, distance(uv, vec2(0.7, 0.25))));
	if (loaded > 0.001) { card = mix(card, texture(art, fill_uv(uv, box_aspect, art_aspect)).rgb, loaded); }
	if (hero_mix > 0.001) { card = mix(card, texture(hero, fill_uv(uv, box_aspect, hero_aspect)).rgb, hero_mix); }
	// A hairline of light along the top edge gives the card a physical edge.
	// It belongs to the card as an object, so it goes when the card becomes the whole screen.
	card += vec3(0.10) * shadow * smoothstep(-2.5, -0.5, d) * smoothstep(0.55, 0.0, uv.y);
	if (sheen >= 0.0) {
		float across = uv.x * 0.62 + uv.y * 0.38;
		float at = (across - mix(-0.25, 1.25, sheen)) / 0.13;
		card += vec3(0.20) * exp(-at * at) * sin(3.14159 * sheen);
	}
	card *= 1.0 - shade;

	float outside = max(d, 0.0);
	float reach = 1.0 - smoothstep(margin * 0.55, margin, outside);
	float sd = max(sd_round_box(p - vec2(0.0, margin * 0.18), half, r), 0.0);
	float shadow_a = shadow * 0.60 * exp(-sd / (margin * 0.22)) * reach;
	float glow_a = focus * (0.50 + 0.12 * breath) * exp(-outside / (margin * (0.30 + 0.04 * breath))) * reach;
	float around_a = clamp(shadow_a + glow_a, 0.0, 1.0);
	vec3 around = c_accent * (glow_a / max(shadow_a + glow_a, 0.0001));
	float ring = focus * (1.0 - smoothstep(0.0, aa, abs(d - 4.0) - 1.4));
	around = mix(around, vec3(1.0), ring);
	around_a = max(around_a, ring);

	COLOR = mix(vec4(around, around_a), vec4(card, 1.0), inside);
	COLOR.a *= opacity;
}
