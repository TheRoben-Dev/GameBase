shader_type canvas_item;
// A soft dark band behind text, so that words stay readable on any artwork.
uniform float strength = 0.6;
uniform float top = 0.0;

void fragment() {
	float a = smoothstep(top, 1.0, UV.y);
	COLOR = vec4(0.0, 0.0, 0.0, a * a * strength);
}
