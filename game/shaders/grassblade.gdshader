shader_type spatial;
render_mode cull_disabled, diffuse_burley;

uniform vec3 base_color : source_color = vec3(0.30, 0.42, 0.16);
uniform vec3 tip_color : source_color = vec3(0.60, 0.72, 0.34);

varying float h;

void vertex() {
	h = UV.y;
	vec3 inst = MODEL_MATRIX[3].xyz;
	VERTEX.x += sin(TIME * 2.1 + inst.x * 0.4 + inst.z * 0.3) * 0.018 * h * h;
	NORMAL = vec3(0.0, 1.0, 0.0);
}

void fragment() {
	ALBEDO = mix(base_color, tip_color, h) * COLOR.rgb;
	ROUGHNESS = 0.9;
	SPECULAR = 0.15;
}
