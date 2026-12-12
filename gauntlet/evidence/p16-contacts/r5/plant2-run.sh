#!/usr/bin/env bash
S=/home/shan/evidence-staging/p16-contacts/r5
docker run --rm --name c-p16-contacts-r5-plant2 --network host -v /var/run/docker.sock:/var/run/docker.sock \
  -v /home/shan/critic/p16-contacts-r5-plant:/src:ro -v $S/plant2:/out -v $S/plant2-inner.sh:/inner.sh:ro \
  -v erp-cache-nuget:/root/.nuget/packages -e TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 -e ERP_TEST_DB_DIRECT=1 \
  erp-toolbox:pw1.63.0-net10 bash /inner.sh
