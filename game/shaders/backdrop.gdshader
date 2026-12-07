shader_type spatial;
render_mode cull_back;

// Distant terrain around the course, coloured by the aerial photo.
uniform sampler2D aerial_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform vec2 origin;   // Godot (x, z) of the photo's north-west corner
uniform vec2 size_m;
uniform float gain = 1.0;
uniform float saturation = 1.45;

varying vec2 world_xz;

void vertex() {
	world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
}

void fragment() {
	vec3 c = texture(aerial_tex, (world_xz - origin) / size_m).rgb;
	ALBEDO = max(mix(vec3(dot(c, vec3(0.2126, 0.7152, 0.0722))), c, saturation), vec3(0.0)) * gain;
	ROUGHNESS = 0.95;
	SPECULAR = 0.2;
}
