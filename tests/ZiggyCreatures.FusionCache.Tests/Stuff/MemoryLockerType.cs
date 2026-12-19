namespace FusionCacheTests.Stuff;

public enum MemoryLockerType
{
	// 1ST PARTY
	RefCounted = 0,
	InnerCache = 1,

	// 3RD PARTY
	AsyncKeyed = 10,
	StripedAsyncKeyed = 11,
}
