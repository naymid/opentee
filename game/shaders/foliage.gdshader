shader_type spatial;
render_mode diffuse_burley;

// Tree canopy on a MultiMesh: per-instance tint (COLOR), lumpy silhouette, gentle sway.
uniform sampler2D noise_tex : filter_linear_mipmap, repeat_enable;
uniform float lumpiness = 0.55;
uniform float sway = 1.0;

varying vec3 wpos;
varying vec3 tint;
varying float local_y;

void vertex() {
	vec3 inst = MODEL_MATRIX[3].xyz;
	float n = textureLod(noise_tex, VERTEX.xz * 0.35 + VERTEX.y * 0.27 + inst.xz * 0.013, 0.0).r;
	VERTEX += NORMAL * (n - 0.5) * lumpiness;
	float s = sin(TIME * 1.1 + inst.x * 0.05 + inst.z * 0.07) * 0.06 * max(VERTEX.y, 0.0) * sway;
	VERTEX.x += s;
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	// Instance colours are authored in sRGB; shading is linear.
	tint = pow(COLOR.rgb, vec3(2.2)) * 1.9;
	local_y = VERTEX.y;
	// Foliage normals lean upward so a canopy is lit like a soft dome (sun and sky from above) instead of
	// its flat underside turning black when seen from the tee.
	NORMAL = normalize(NORMAL + vec3(0.0, 1.3, 0.0));
}

void fragment() {
	float n = texture(noise_tex, wpos.xz * 0.21 + wpos.y * 0.13).r;
	float n2 = texture(noise_tex, (wpos.xy + wpos.zy) * 0.9).r;
	vec3 c = tint * mix(0.72, 1.18, n) * mix(0.82, 1.12, n2);
	// Darker underneath, like self-shadowed leaves.
	c *= mix(0.55, 1.0, smoothstep(-0.5, 0.35, local_y));
	ALBEDO = c;
	// Light through the leaves keeps back-lit trees from turning into black cut-outs.
	BACKLIGHT = c * 0.55;
	ROUGHNESS = 0.95;
	SPECULAR = 0.08;
}
