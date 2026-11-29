shader_type spatial;
render_mode diffuse_toon, specular_toon;

uniform vec4 albedo_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform sampler2D albedo_texture : source_color, hint_default_white;
uniform bool use_albedo_texture = false;
uniform vec4 shadow_tint : source_color = vec4(0.62, 0.64, 0.78, 1.0);
uniform float cel_threshold : hint_range(-0.5, 0.5) = 0.08;
uniform float cel_smoothness : hint_range(0.001, 0.2) = 0.03;
uniform float rim_strength : hint_range(0.0, 1.0) = 0.28;
uniform float rim_power : hint_range(1.0, 8.0) = 3.5;

void fragment() {
	vec4 base = albedo_color;
	if (use_albedo_texture) {
		base *= texture(albedo_texture, UV);
	}
	ALBEDO = base.rgb;
	ROUGHNESS = 0.85;
	METALLIC = 0.0;
}

void light() {
	float ndotl = dot(NORMAL, LIGHT);
	float band = smoothstep(cel_threshold - cel_smoothness, cel_threshold + cel_smoothness, ndotl * ATTENUATION);
	vec3 lit = mix(ALBEDO * shadow_tint.rgb, ALBEDO, band);
	float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), rim_power) * rim_strength * max(0.0, band);
	DIFFUSE_LIGHT += (lit + vec3(rim)) * LIGHT_COLOR / PI;
}
