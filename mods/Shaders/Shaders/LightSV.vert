// One triangle that covers everything, for the passes of the new light. See LightFieldRenderer.cs
void main()
{
	vec2 p = vec2(float((gl_VertexIndex << 1) & 2), float(gl_VertexIndex & 2));
	gl_Position = vec4(p * 2.0f - 1.0f, 0.5f, 1.0f);
}
