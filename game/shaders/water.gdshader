shader_type spatial;
render_mode cull_disabled, specular_schlick_ggx;

// Ocean and ponds: deep colour, small moving waves, sky reflection through the environment.
uniform sampler2D noise_tex : filter_linear_mipmap, repeat_enable;
uniform vec3 deep : source_color = vec3(0.05, 0.16, 0.22);
uniform vec3 shallow : source_color = vec3(0.10, 0.30, 0.33);
uniform float wave_scale = 0.06;
uniform float wave_speed = 0.02;

varying vec2 world_xz;

void vertex() {
	world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
}

void fragment() {
	vec2 p = world_xz;
	float t = TIME * wave_speed;
	float a = texture(noise_tex, p * wave_scale + vec2(t, t * 0.6)).r;
	float b = texture(noise_tex, p * wave_scale * 2.3 - vec2(t * 0.8, t * 1.1)).r;
	float c = texture(noise_tex, p * 0.004 + vec2(t * 0.1)).r;
	vec2 slope = vec2(a - 0.5, b - 0.5) * 0.6;
	vec3 n = normalize(vec3(slope.x, 1.0, slope.y));
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
	ALBEDO = mix(deep, shallow, c * 0.6);
	ROUGHNESS = 0.06;
	METALLIC = 0.0;
	SPECULAR = 0.6;
}
