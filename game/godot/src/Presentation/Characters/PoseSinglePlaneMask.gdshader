shader_type spatial;

// Single-plane silhouette transition.
//
// The two sprite layers in Sprite3DPoseRenderer each fade their alpha, so a
// mid-fade silhouette is genuinely translucent and the two black layers can
// draw over each other. This prototype samples both approved alpha masks on one
// quad and chooses one source per pixel with an ordered threshold. Solid regions
// therefore stay fully opaque for the whole transition; only the source masks'
// antialiased edges contribute partial alpha. No textures are generated or
// altered.
render_mode unshaded, cull_disabled, depth_draw_never, blend_mix, shadows_disabled;

uniform sampler2D texture_a : source_color, filter_linear, repeat_disable;
uniform sampler2D texture_b : source_color, filter_linear, repeat_disable;
uniform float blend : hint_range(0.0, 1.0) = 0.0;
uniform vec4 silhouette : source_color = vec4(0.0, 0.0, 0.0, 1.0);

float ordered_threshold(vec2 pixel) {
    // Interleaved gradient noise: a stable, screen-space ordered threshold.
    return fract(52.9829189 * fract(dot(pixel, vec2(0.06711056, 0.00583715))));
}

void fragment() {
    float mask_a = texture(texture_a, UV).a;
    float mask_b = texture(texture_b, UV).a;
    float choose_b = step(ordered_threshold(FRAGCOORD.xy), blend);
    float coverage = mix(mask_a, mask_b, choose_b);

    ALBEDO = silhouette.rgb;
    ALPHA = coverage * silhouette.a;
}
