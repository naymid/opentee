shader_type spatial;
render_mode unshaded, cull_disabled, blend_mix, depth_draw_never;

// Ball tracer ribbon: colour in vertex COLOR, soft edges across the ribbon (UV.x 0..1).
uniform float glow = 1.0;

void fragment() {
	float edge = 1.0 - abs(UV.x * 2.0 - 1.0);
	float a = smoothstep(0.0, 0.6, edge);
	ALBEDO = COLOR.rgb * glow;
	ALPHA = COLOR.a * a;
}
