shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

// Range turf: mowed fairway with stripes, rough outside it, hills beyond. Works in every renderer.
uniform sampler2D grass_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grass_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D dirt_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D variation : filter_linear_mipmap, repeat_enable;
uniform float fairway_half_width = 70.0;
uniform float fairway_start = -15.0;
uniform float fairway_end = 330.0;
uniform float stripe_width = 7.5;
uniform vec3 fairway_tint : source_color = vec3(0.80, 0.96, 0.60);
uniform vec3 rough_tint : source_color = vec3(0.66, 0.74, 0.44);
uniform vec3 hill_tint : source_color = vec3(0.56, 0.64, 0.42);

varying vec3 wpos;

// Anti-aliased square wave (0/1 bands) so mowing stripes don't stair-step at a distance.
float aa_square(float x) {
	float tri = abs(fract(x) - 0.5) * 2.0;
	float w = fwidth(x) * 2.0;
	return smoothstep(0.5 - w, 0.5 + w, tri);
}

void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec2 uv = wpos.xz;
	vec3 g1 = texture(grass_albedo, uv / 2.2).rgb;
	vec3 g2 = texture(grass_albedo, uv / 9.7 + vec2(0.37, 0.11)).rgb;
	vec3 grass = mix(g1, g2, 0.4);
	float n = texture(variation, uv / 140.0).r;
	float n2 = texture(variation, uv / 21.0 + vec2(0.5)).r;
	float fwd = -wpos.z;
	float side = abs(wpos.x);
	float fw = (1.0 - smoothstep(fairway_half_width - 3.0, fairway_half_width + 3.0, side + (n2 - 0.5) * 8.0))
		* smoothstep(fairway_start - 3.0, fairway_start + 3.0, fwd)
		* (1.0 - smoothstep(fairway_end - 12.0, fairway_end + 12.0, fwd + (n2 - 0.5) * 20.0));
	// Mowing stripes down the range, a faint cross-cut, both fading with distance like real turf sheen.
	float stripe = aa_square((wpos.x + stripe_width * 0.5) / (2.0 * stripe_width));
	float cross_cut = aa_square(fwd / (stripe_width * 6.0));
	float dist = length(wpos - CAMERA_POSITION_WORLD);
	float sheen = mix(1.0, 0.55, smoothstep(150.0, 450.0, dist));
	vec3 fair = grass * fairway_tint * (1.0 + (stripe - 0.5) * 0.30 * sheen) * (1.0 + (cross_cut - 0.5) * 0.06);
	float hill = smoothstep(0.3, 8.0, wpos.y);
	vec3 rough = grass * mix(rough_tint, hill_tint, hill);
	vec3 dirt = texture(dirt_albedo, uv / 3.5).rgb;
	rough = mix(rough, dirt * vec3(0.85, 0.85, 0.7), smoothstep(0.7, 0.9, n2) * 0.18 * (1.0 - fw));
	vec3 col = mix(rough, fair, fw);
	col *= mix(0.9, 1.08, n);
	ALBEDO = col;
	ROUGHNESS = 0.93;
	SPECULAR = 0.22;
	NORMAL_MAP = texture(grass_normal, uv / 2.2).rgb;
	NORMAL_MAP_DEPTH = mix(0.7, 0.0, smoothstep(30.0, 200.0, dist));
}
