shader_type spatial;
render_mode diffuse_burley;

// Target green: smooth, bright, finely striped. Fringe is the same shader with a darker tint.
uniform sampler2D grass_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 tint : source_color = vec3(0.70, 1.0, 0.50);
uniform float stripe_width = 1.6;

varying vec3 wpos;

void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec3 g = texture(grass_albedo, wpos.xz / 0.9).rgb;
	float l = dot(g, vec3(0.333));
	g = mix(vec3(l), g, 0.35) * 1.55;
	float sx = (wpos.x + wpos.z * 0.15) / (2.0 * stripe_width);
	float tri = abs(fract(sx) - 0.5) * 2.0;
	float aw = fwidth(sx) * 2.0;
	float stripe = smoothstep(0.5 - aw, 0.5 + aw, tri);
	ALBEDO = g * tint * (0.94 + stripe * 0.12);
	ROUGHNESS = 0.78;
	SPECULAR = 0.3;
}
