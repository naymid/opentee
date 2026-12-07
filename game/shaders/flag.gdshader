shader_type spatial;
render_mode cull_disabled, diffuse_burley;

uniform vec3 color : source_color = vec3(0.88, 0.18, 0.14);
uniform float wave = 1.0;

void vertex() {
	float u = clamp(VERTEX.x / 0.6, 0.0, 1.0);
	float seed = MODEL_MATRIX[3].x * 0.37 + MODEL_MATRIX[3].z * 0.11;
	VERTEX.z += sin(TIME * 5.5 + seed - u * 7.0) * 0.07 * u * wave;
	VERTEX.y -= u * u * 0.04;
}

void fragment() {
	ALBEDO = color * (FRONT_FACING ? 1.0 : 0.85);
	ROUGHNESS = 0.85;
}
