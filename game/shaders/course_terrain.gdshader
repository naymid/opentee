shader_type spatial;
render_mode cull_back, depth_draw_opaque;

// Course terrain. The mesh is a flat grid chunk; heights come from the same 1 m grid the ball physics uses.
// Surfaces come from a splat map built from the course's surface map:
//   r = mow level (0 rough, .4 first cut, .75 fairway/tee, .87 fringe, 1 green)
//   g = bunker sand, b = cart path, a = use the aerial photo (natural ground and everything out of bounds)

uniform sampler2D height_tex : filter_nearest, repeat_disable;
uniform sampler2D normal_tex : filter_linear_mipmap, repeat_disable;
uniform sampler2D splat_tex : filter_linear_mipmap, repeat_disable;
uniform sampler2D stripe_tex : filter_nearest, repeat_disable;
uniform sampler2D aerial_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D grass_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grass_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D dirt_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D variation : filter_linear_mipmap, repeat_enable;

uniform vec2 grid_origin;      // Godot (x, z) of height texel (0, 0)
uniform float grid_res = 1.0;
uniform ivec2 grid_size;
uniform float surf_res = 0.5;
uniform vec2 surf_size;
uniform float stripe_res = 4.0;
uniform ivec2 stripe_size;
uniform vec2 aerial_size_m;
uniform float skirt_depth = 2.0;

uniform vec3 rough_tint : source_color = vec3(0.21, 0.35, 0.10);
uniform vec3 fairway_tint : source_color = vec3(0.27, 0.48, 0.13);
uniform vec3 green_tint : source_color = vec3(0.29, 0.55, 0.15);
uniform vec3 sand_tint : source_color = vec3(0.74, 0.66, 0.52);
uniform vec3 path_tint : source_color = vec3(0.50, 0.48, 0.45);
uniform float aerial_gain = 0.86;
uniform float aerial_saturation = 1.45; // the photo is already lit and hazy; restore some colour after shading

varying vec2 world_xz;
varying float world_y;

void vertex() {
	vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	ivec2 t = clamp(ivec2(round((wp.xz - grid_origin) / grid_res)), ivec2(0), grid_size - ivec2(1));
	float h = texelFetch(height_tex, t, 0).r;
	VERTEX.y = h - COLOR.r * skirt_depth;
	world_xz = wp.xz;
	world_y = h;
}

float stripes(vec2 p, float width) {
	ivec2 t = clamp(ivec2(round((p - grid_origin) / stripe_res)), ivec2(0), stripe_size - ivec2(1));
	float ang = texelFetch(stripe_tex, t, 0).r * 3.14159265;
	// Mowing runs along the hole (physics X = north = Godot -z); bands alternate across it.
	vec2 across = vec2(cos(ang), sin(ang));
	float x = dot(p, across) / width;
	float tri = abs(fract(x) - 0.5) * 2.0;
	float w = fwidth(x) * 2.0;
	return smoothstep(0.5 - w, 0.5 + w, tri) * 2.0 - 1.0;
}

void fragment() {
	vec2 p = world_xz;
	vec2 rel = p - grid_origin;
	vec4 sp = texture(splat_tex, (rel / surf_res + 0.5) / surf_size);
	vec3 n = texture(normal_tex, (rel / grid_res + 0.5) / vec2(grid_size)).xyz * 2.0 - 1.0;
	float dist = length(VERTEX);
	float near = 1.0 - smoothstep(30.0, 140.0, dist);
	float mid = 1.0 - smoothstep(80.0, 420.0, dist);

	float v1 = texture(variation, p * 0.0045).r;
	float v2 = texture(variation, p * 0.031 + 0.37).r;
	vec3 g = texture(grass_albedo, p * 0.33).rgb;
	float glum = dot(g, vec3(0.333));
	float glum2 = dot(texture(grass_albedo, p * 0.067 + 0.43).rgb, vec3(0.333));
	// Turf texture: fine blades up close, a coarser pass at mid range (the texture averages 0.33).
	float detail = mix(1.0, 0.45 + glum * 1.65, near * 0.85 + 0.15) * mix(1.0, 0.62 + glum2 * 1.15, mid * 0.7);
	float macro = 0.80 + 0.40 * v1 + 0.12 * (v2 - 0.5);

	float mow = sp.r;
	vec3 col = rough_tint * macro * detail;
	vec3 firstcut = mix(rough_tint, fairway_tint, 0.45) * macro * detail;
	float fs = stripes(p, 9.0);
	vec3 fairway = fairway_tint * (0.92 + 0.16 * v1) * mix(1.0, detail, 0.6) * (1.0 + 0.14 * fs);
	vec3 fringe = mix(fairway_tint, green_tint, 0.5) * (0.95 + 0.1 * v2) * mix(1.0, detail, 0.4);
	float gs = stripes(p, 3.2);
	vec3 green = green_tint * (0.97 + 0.06 * v2) * mix(1.0, detail, 0.25) * (1.0 + 0.11 * gs);
	col = mix(col, firstcut, smoothstep(0.22, 0.48, mow));
	col = mix(col, fairway, smoothstep(0.58, 0.70, mow));
	col = mix(col, fringe, smoothstep(0.81, 0.86, mow));
	col = mix(col, green, smoothstep(0.93, 0.98, mow));

	vec3 dirt = texture(dirt_albedo, p * 0.25).rgb;
	float sand = smoothstep(0.42, 0.58, sp.g + (v2 - 0.5) * 0.25);
	vec3 sandc = sand_tint * (0.6 + 1.15 * dot(dirt, vec3(0.333))) * (0.92 + 0.16 * v1);
	col = mix(col, sandc, sand);

	float path = smoothstep(0.42, 0.58, sp.b + (v2 - 0.5) * 0.12);
	col = mix(col, path_tint * (0.85 + 0.25 * v2), path);

	float aer = smoothstep(0.30, 0.70, sp.a);
	// Natural ground: the aerial photo gives the colour. Up close it is broken up with real ground texture
	// (dry grass where the photo is green, soil where it is brown), and a small UV wobble stops its 0.6 m
	// pixels from smearing into streaks.
	vec2 wob = (vec2(v2, texture(variation, p * 0.043 + 0.71).r) - 0.5) * 1.6;
	vec3 photo = texture(aerial_tex, (rel + wob) / aerial_size_m).rgb;
	float veg = smoothstep(-0.01, 0.06, photo.g - 0.5 * (photo.r + photo.b));
	photo = max(mix(vec3(dot(photo, vec3(0.2126, 0.7152, 0.0722))), photo, aerial_saturation), vec3(0.0)) * aerial_gain;
	float dl = dot(dirt, vec3(0.333));
	float ground = mix(0.5 + dl * 1.45, 0.45 + glum * 1.65, veg);
	photo *= mix(1.0, ground, near * 0.85 + mid * 0.1) * mix(1.0, 0.62 + glum2 * 1.15, mid * 0.5 * veg);
	// Cliffs and steep banks: a top-down photo smears down a vertical face, so take only its broad colour
	// there and add soil texture projected sideways, with faint horizontal strata.
	float steep = smoothstep(0.35, 0.65, 1.0 - n.y);
	vec2 side_uv = abs(n.x) > abs(n.z) ? vec2(p.y, world_y) : vec2(p.x, world_y);
	float sdl = dot(texture(dirt_albedo, side_uv * 0.22).rgb, vec3(0.333));
	vec3 broad = textureLod(aerial_tex, rel / aerial_size_m, 4.0).rgb;
	broad = max(mix(vec3(dot(broad, vec3(0.2126, 0.7152, 0.0722))), broad, aerial_saturation), vec3(0.0)) * aerial_gain;
	float strata = 0.9 + 0.1 * sin(world_y * 2.7 + v2 * 5.0);
	vec3 cliff = broad * (0.45 + sdl * 1.6) * strata;
	photo = mix(photo, cliff, steep);
	col = mix(col, photo, aer);

	ALBEDO = col;
	ROUGHNESS = mix(mix(0.88, 0.95, sand), 0.8, path);
	SPECULAR = 0.25;

	// Lidar normals, plus grass blade detail up close on turf.
	vec3 nd = texture(grass_normal, p * 0.33).xyz * 2.0 - 1.0;
	float turf = (1.0 - sand) * (1.0 - path) * (1.0 - aer);
	n = normalize(n + vec3(nd.x, 0.0, nd.y) * 0.25 * near * turf);
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
}
