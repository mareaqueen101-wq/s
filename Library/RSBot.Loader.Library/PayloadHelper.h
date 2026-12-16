#pragma once

#include <iostream>
#include <fstream>
#include <string>

using namespace std;

constexpr int MaxPayloadStringLength = 16 * 1024;

template <typename T>
bool PayloadRead(ifstream& stream, T& dst)
{
	stream.read(reinterpret_cast<char*>(&dst), sizeof(T));
	return stream.good() && stream.gcount() == static_cast<std::streamsize>(sizeof(T));
}

inline bool PayloadReadString(ifstream& stream, string& dst)
{
	int nLength = 0;
	if (!PayloadRead(stream, nLength) || nLength < 0 || nLength > MaxPayloadStringLength)
	{
		dst.clear();
		return false;
	}

	if (nLength == 0)
	{
		dst.clear();
		return true;
	}

	dst.resize(static_cast<size_t>(nLength));
	stream.read(&dst[0], nLength);
	if (!stream.good() || stream.gcount() != static_cast<std::streamsize>(nLength))
	{
		dst.clear();
		return false;
	}

	return true;
}

template <typename T>
void PayloadWrite(ofstream& stream, T& src)
{
	stream.write(reinterpret_cast<char*>(&src), sizeof(T));
}

inline void PayloadWriteString(ofstream& stream, string& src)
{
	int nLength = static_cast<int>(src.size());
	PayloadWrite(stream, nLength);

	stream.write(src.c_str(), nLength);
}
