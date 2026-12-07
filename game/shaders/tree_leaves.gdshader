shader_type spatial;
render_mode cull_disabled, diffuse_burley, depth_draw_opaque;

// Alpha-cut leaf cards on card trees. Vertex grey = ambient occlusion inside the crown,
// instance colour (MultiMesh) = per-tree tint. Normals come from the mesh (out of the crown)
// and are kept for both faces so a crown shades as one volume.
uniform sampler2D leaves : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform float sway = 1.0;
uniform float cutoff = 0.42;
uniform float desaturate = 0.0;
uniform float gain = 1.0;

varying vec3 vn;

void vertex() {
	vec3 inst = MODEL_MATRIX[3].xyz;
	float lift = max(VERTEX.y - 3.0, 0.0);
	float w = sin(TIME * 1.25 + inst.x * 0.07 + inst.z * 0.05) * 0.010 + sin(TIME * 3.3 + VERTEX.x * 1.7 + inst.z) * 0.004;
	VERTEX.xz += vec2(w, w * 0.7) * lift * sway;
	vn = (MODELVIEW_MATRIX * vec4(NORMAL, 0.0)).xyz;
}

void fragment() {
	vec4 t = texture(leaves, UV);
	vec3 c = mix(t.rgb, vec3(dot(t.rgb, vec3(0.3, 0.5, 0.2))), desaturate) * gain;
	ALBEDO = c * COLOR.rgb;
	ALPHA = t.a;
	ALPHA_SCISSOR_THRESHOLD = cutoff;
	// Smooth cut-out edges where MSAA is on (alpha to coverage); harmless without it.
	ALPHA_ANTIALIASING_EDGE = 0.3;
	ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(leaves, 0));
	NORMAL = normalize(vn);
	BACKLIGHT = ALBEDO * 0.6;
	ROUGHNESS = 0.9;
	SPECULAR = 0.12;
}
