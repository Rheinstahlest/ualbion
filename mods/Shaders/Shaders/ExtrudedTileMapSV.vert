#include "ExtrudedTileMapSV.h.vert"

void main()
{
	uint textureType = TF_TEXTURE_TYPE_WALL;
	if (gl_VertexIndex < 4) textureType = TF_TEXTURE_TYPE_FLOOR;
	else if (gl_VertexIndex < 8) textureType = TF_TEXTURE_TYPE_CEILING;

	oTexCoords = (textureType == TF_TEXTURE_TYPE_WALL)
		? iTexCoords * iWallSize
		: iTexCoords;

	oTextures = iTextures;
	oFlags = (iFlags & ~TF_TEXTURE_TYPE_MASK) | textureType;

	if (   (textureType == TF_TEXTURE_TYPE_FLOOR   && ((oTextures & 0x000000ffU) == 0))
		|| (textureType == TF_TEXTURE_TYPE_CEILING && ((oTextures & 0x0000ff00U) == 0))
		|| (textureType == TF_TEXTURE_TYPE_WALL    && ((oTextures & 0x00ff0000U) == 0))
	)
	{
		gl_Position = vec4(0, 1e12, 0, 1); // Inactive faces/vertices get relegated to waaaay above the origin
		oViewDepth = 0;
		oLocal = vec3(0);
		oRelative = vec3(0);
	}
	else
	{
		float cosX = cos(uRotation.x);
		float sinX = sin(uRotation.x);
		mat3 instanceRotX = mat3(
			1, 0, 0,
			0, cosX, -sinX,
			0, sinX, cosX);

		float cosY = cos(uRotation.y);
		float sinY = sin(uRotation.y);
		mat3 instanceRotY = mat3(
			cosY, 0, sinY,
			0, 1, 0,
			-sinY, 0, cosY);

		mat3 mScale = mat3(uScale.x, 0, 0, 0, uScale.y, 0, 0, 0, uScale.z);
		mat3 mWorld = instanceRotX * instanceRotY * mScale;

		uint index = iIndex; // The tiles are sorted by their distance, see EtmWindow.cs
		uint j = index / uWidth;
		uint i = index - j * uWidth;
		
		vec3 instPos = uOrigin.xyz + i * uHorizontalSpacing.xyz + j * uVerticalSpacing.xyz;
		vec3 worldSpace = mWorld * iPosition + instPos;
		vec4 viewSpace = uView * vec4(worldSpace, 1);
		oViewDepth = length(viewSpace.xyz); // #39: radial distance from camera (sign-agnostic)
		oLocal = iPosition;
		oRelative = transpose(mat3(uView)) * viewSpace.xyz;
		gl_Position = uProjection * viewSpace;

		if (textureType == TF_TEXTURE_TYPE_FLOOR)
			gl_Position.z = gl_Position.w * 0.999999f; // Behind everything else
		else if (textureType == TF_TEXTURE_TYPE_WALL)
		{
			// The back of see-through walls (e.g. open doors) is visible too. Push it back a little so that it
			// doesn't fight with the wall of the neighbouring tile, which lies in exactly the same place.
			uint side = (uint(gl_VertexIndex) - 8U) / 4U; // The order in Cube.cs: back, front, left, right
			vec3 outward = side == 0U ? vec3(0, 0, -1) : side == 1U ? vec3(0, 0, 1) : side == 2U ? vec3(-1, 0, 0) : vec3(1, 0, 0);
			if (dot(mWorld * outward, oRelative) > 0.0f)
				gl_Position.z += 0.00002f * gl_Position.w;
		}

		if ((uEngineFlags & EF_FLIP_DEPTH_RANGE) != 0)
			gl_Position.z = gl_Position.w - gl_Position.z;
	}
}
