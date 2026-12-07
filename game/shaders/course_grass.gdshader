shader_type spatial;
render_mode cull_disabled, diffuse_burley, skip_vertex_transform;

// Grass blades around the camera. The MultiMesh holds clumps on a fixed lattice in [-radius, radius]^2;
// each clump wraps to the copy of its lattice point nearest the camera, so the patch follows the camera
// without blades sliding. Height and mask come from the course's height grid and splat map.

uniform sampler2D height_tex : filter_nearest, repeat_disable;
uniform sampler2D splat_tex : filter_linear, repeat_disable;
uniform sampler2D variation : filter_linear_mipmap, repeat_enable;
uniform vec2 grid_origin;
uniform float grid_res = 1.0;
uniform ivec2 grid_size;
uniform float surf_res = 0.5;
uniform vec2 surf_size;
uniform float radius = 30.0;
uniform sampler2D aerial_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform vec2 aerial_size_m = vec2(1.0);

uniform vec3 rough_base : source_color = vec3(0.12, 0.20, 0.06);
uniform vec3 rough_tip : source_color = vec3(0.33, 0.47, 0.15);
uniform vec3 fairway_base : source_color = vec3(0.17, 0.30, 0.08);
uniform vec3 fairway_tip : source_color = vec3(0.32, 0.52, 0.16);

varying float h;
varying float mowv;
varying float tone;
varying float wildv;
varying vec3 wildc;

float height_at(vec2 p) {
	vec2 g = (p - grid_origin) / grid_res;
	ivec2 i = ivec2(floor(g));
	vec2 f = fract(g);
	ivec2 m = grid_size - ivec2(1);
	float a = texelFetch(height_tex, clamp(i, ivec2(0), m), 0).r;
	float b = texelFetch(height_tex, clamp(i + ivec2(1, 0), ivec2(0), m), 0).r;
	float c = texelFetch(height_tex, clamp(i + ivec2(0, 1), ivec2(0), m), 0).r;
	float d = texelFetch(height_tex, clamp(i + ivec2(1, 1), ivec2(0), m), 0).r;
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

void vertex() {
	vec3 lattice = MODEL_MATRIX[3].xyz;
	vec2 cam = CAMERA_POSITION_WORLD.xz;
	vec2 span = vec2(2.0 * radius);
	vec2 p = cam + mod(lattice.xz - cam + radius, span) - radius;

	vec4 sp = texture(splat_tex, ((p - grid_origin) / surf_res + 0.5) / surf_size);
	float mow = sp.r;
	// Blade length by cut: rough full, first cut shorter, fairway and tee a short carpet, none on greens.
	float len = mix(0.62, 0.36, smoothstep(0.2, 0.42, mow));
	len = mix(len, 0.16, smoothstep(0.55, 0.72, mow));
	len *= 1.0 - smoothstep(0.84, 0.9, mow);
	len *= 1.0 - smoothstep(0.25, 0.5, sp.g + sp.b);   // sand and paths
	// Natural ground (and water / out of bounds) uses the aerial photo: wild grass where the photo is green,
	// none on soil, rock, sand or water.
	float wild = smoothstep(0.3, 0.6, sp.a);
	vec3 ph = textureLod(aerial_tex, (p - grid_origin) / aerial_size_m, 2.0).rgb;
	float veg = smoothstep(0.0, 0.05, ph.g - 0.5 * (ph.r + ph.b));
	len = mix(len, 0.85 * veg, wild);
	wildv = wild;
	wildc = max(mix(vec3(dot(ph, vec3(0.2126, 0.7152, 0.0722))), ph, 1.5), vec3(0.0)) * 0.85;
	float v = texture(variation, p * 0.05).r;
	len *= 0.45 + 1.0 * v * (0.6 + 0.8 * hash(lattice.xz + 7.7));
	float d = length(p - cam);
	len *= 1.0 - smoothstep(radius * 0.65, radius * 0.97, d);
	// Thin the short carpet: every clump in the rough, a third on the fairway.
	float keep = mix(1.0, 0.6, smoothstep(0.55, 0.72, mow));
	if (hash(lattice.xz) > keep) len = 0.0;

	h = UV.y;
	mowv = mow;
	tone = v + hash(lattice.xz + 3.1) * 0.25;
	vec3 local = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - lattice;
	local *= len;
	float sway = sin(TIME * 1.7 + p.x * 0.35 + p.y * 0.27) * 0.05 + sin(TIME * 3.1 + p.x * 1.3) * 0.015;
	local.xz += vec2(sway, sway * 0.6) * h * h * len;
	vec3 world = vec3(p.x, height_at(p), p.y) + local;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
}

void fragment() {
	float fw = smoothstep(0.5, 0.7, mowv);
	vec3 base = mix(rough_base, fairway_base, fw);
	vec3 tip = mix(rough_tip, fairway_tip, fw);
	vec3 c = mix(base, tip, smoothstep(0.0, 1.0, h)) * (0.82 + 0.36 * tone) * COLOR.rgb;
	c = mix(c, wildc * mix(0.55, 1.2, h) * (0.82 + 0.36 * tone), wildv);
	ALBEDO = c;
	BACKLIGHT = c * 0.45 * h;
	ROUGHNESS = 0.85;
	SPECULAR = 0.2;
}
