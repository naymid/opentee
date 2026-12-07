shader_type canvas_item;

// Pin marker: pixels under the ball tracer are cut away so the 3D tracer shows through,
// which reads as the tracer passing in front of the marker (with its true colour).
uniform vec2 canvas_size = vec2(1920.0, 1080.0);
uniform vec4 segs[48];   // xy = start, zw = end, in canvas pixels
uniform int count = 0;
uniform float half_w = 3.0;

void fragment() {
	vec4 c = texture(TEXTURE, UV) * COLOR;
	vec2 p = SCREEN_UV * canvas_size;
	float d = 1e6;
	for (int i = 0; i < count; i++) {
		vec2 a = segs[i].xy;
		vec2 ab = segs[i].zw - a;
		float t = clamp(dot(p - a, ab) / max(dot(ab, ab), 1e-4), 0.0, 1.0);
		d = min(d, length(p - a - ab * t));
	}
	c.a *= smoothstep(half_w * 0.55, half_w + 1.5, d);
	COLOR = c;
}
